# Order Tracking — Teste Prático Desenvolvedor .NET

Sistema de integração para consolidar pedidos e permitir que clientes rastreiem suas entregas.
A API recebe pedidos, publica em uma fila, um consumidor processa de forma **assíncrona** e grava no
**SQL Server**, com **cache no MongoDB**, logs estruturados com **Serilog** e **observabilidade** ponta a ponta via OpenTelemetry.

## Requisitos atendidos

| # | Requisito | Onde |
|---|-----------|------|
| 1 | API REST em **.NET 10** com `POST /orders`, `GET /orders/{id}`, `GET /orders` | `src/OrderTracking.Api` |
| 2 | Mensageria (**RabbitMQ**) + consumidor que lê a fila e grava no SQL Server | `Infrastructure/Messaging`, `src/OrderTracking.Worker` |
| 3 | **SQL Server** para armazenar pedidos | `Infrastructure/Persistence` (EF Core 10) |
| 3 (dif.) | Cache em **MongoDB** para consultas rápidas | `Infrastructure/Cache` |
| 4 | Frontend (**Blazor**): cadastrar pedido e listar pedidos | `src/OrderTracking.Web` |
| 5 (dif.) | **Dockerfile** de cada aplicação + pipeline **CI/CD no Azure DevOps** | `src/*/Dockerfile`, `docker-compose.yml`, `azure-pipelines.yml` |
| 6 (dif.) | Logging estruturado com **Serilog** + métricas/traces com **OpenTelemetry** | `src/OrderTracking.ServiceDefaults` |
| 7 (dif.) | Testes **unitários e de integração** dos endpoints | `tests/OrderTracking.Tests` |
| Entrega | Frontend em **localhost:3000** consumindo a API em **localhost:5000** | `docker-compose.yml`, `launchSettings.json` |
| Entrega | SOLID, Clean Code e **tratamento de exceções** | camadas + `Api/ErrorHandling/GlobalExceptionHandler.cs` |

## Arquitetura

```mermaid
flowchart LR
    U[Usuário] --> W[Blazor Web<br/>:3000]
    W -->|HTTP| A[Orders API<br/>:5000]
    A -->|publish + traceparent| Q[(RabbitMQ<br/>fila orders)]
    A -->|status Pending| M[(MongoDB<br/>cache)]
    A -->|GET cache miss / lista| S[(SQL Server)]
    A -->|GET por id| M
    Q -->|consume, ack manual| C[Worker<br/>consumidor]
    C -->|INSERT idempotente| S
    C -->|status Processed| M
    Q -.->|falha 2x / inválida| D[(orders.dlq)]
    A & C & W -.->|OTLP| O[Aspire Dashboard<br/>:18888]
```

**Fluxo de um pedido**

1. `POST /orders` valida o corpo, publica `OrderCreatedMessage` no RabbitMQ (mensagem persistente, *publisher confirms*)
   e grava no cache o status **Pending**. Responde **202 Accepted** com `Location: /orders/{id}`.
2. O **Worker** consome a mensagem (ack manual), persiste no SQL Server e atualiza o cache para **Processed**.
3. `GET /orders/{id}` usa *cache-aside*: MongoDB → (miss) SQL Server → repovoa o cache.
   Isso permite rastrear o pedido imediatamente, mesmo antes de ser processado.
4. `GET /orders` lista do SQL Server (paginado: `?page=1&pageSize=50`, máx. 100).

### Estrutura da solução

```
src/
  OrderTracking.Domain           Entidade Order + invariantes (sem dependências)
  OrderTracking.Application      Casos de uso (OrderService, OrderMessageProcessor), contratos, validação, telemetria
  OrderTracking.Infrastructure   EF Core/SQL Server, MongoDB (cache), RabbitMQ (publisher/topologia), health checks
  OrderTracking.ServiceDefaults  OpenTelemetry (logs/traces/métricas) + endpoints /health e /alive
  OrderTracking.Api              Minimal API + OpenAPI + Scalar
  OrderTracking.Worker           BackgroundService consumidor da fila
  OrderTracking.Web              Blazor Web App (Interactive Server)
tests/
  OrderTracking.Tests            Testes unitários + integração da API (WebApplicationFactory)
```

## Como executar

### Opção 1 — tudo no Docker (recomendado)

Pré-requisito: Docker Desktop.

```bash
docker compose up --build
```

| Serviço | URL |
|---------|-----|
| Frontend Blazor | http://localhost:3000 |
| API (Scalar / OpenAPI) | http://localhost:5000/scalar |
| Health check da API | http://localhost:5000/health |
| RabbitMQ Management | http://localhost:15672 (guest / guest) |
| Aspire Dashboard (logs, traces, métricas) | http://localhost:18888 |

> Na primeira subida o SQL Server leva ~30s para ficar pronto; o Worker aguarda e cria o banco automaticamente.

### Opção 2 — serviços .NET local + infraestrutura no Docker

Pré-requisito: .NET 10 SDK.

```bash
docker compose up -d sqlserver rabbitmq mongodb aspire-dashboard
dotnet run --project src/OrderTracking.Worker
dotnet run --project src/OrderTracking.Api     # http://localhost:5000
dotnet run --project src/OrderTracking.Web     # http://localhost:3000
```

### Testes

```bash
dotnet test
```

Os testes não precisam de infraestrutura: SQL Server, MongoDB e RabbitMQ são substituídos por fakes em memória.

## Endpoints

| Método | Rota | Descrição | Respostas |
|--------|------|-----------|-----------|
| POST | `/orders` | Recebe `{ id?, cliente, valor, dataPedido? }` e envia para a fila | 202, 400, 503 |
| GET | `/orders/{id}` | Consulta um pedido (cache → SQL Server) | 200, 404 |
| GET | `/orders?page=&pageSize=` | Lista pedidos do SQL Server | 200 |
| GET | `/health` | Status de SQL Server, MongoDB e RabbitMQ (JSON) | 200, 503 |
| GET | `/alive` | Liveness | 200 |

Exemplo:

```bash
curl -X POST http://localhost:5000/orders \
  -H "Content-Type: application/json" \
  -d '{"cliente":"Maria Silva","valor":199.90,"dataPedido":"2026-12-10T14:30:00Z"}'
```

Há também o arquivo `src/OrderTracking.Api/OrderTracking.Api.http` para usar no Visual Studio / Rider / VS Code.

## Decisões técnicas

**Mensageria (RabbitMQ)**
- Fila durável `orders` com *dead-letter queue* `orders.dlq`.
- Mensagens persistentes e *publisher confirms*: a API só responde 202 depois que o broker confirmou o recebimento.
- Consumidor com **ack manual** após o commit no banco (*at-least-once*) e `prefetch` configurável.
- **Idempotência**: o Id do pedido é a chave primária e o processador ignora mensagens já processadas.
- Retentativa: 1ª falha → devolve para a fila; 2ª falha ou JSON inválido → DLQ.
- Reconexão automática do consumidor se o broker cair.

**Banco de dados**
- SQL Server via EF Core 10, com `EnableRetryOnFailure` e índice em `DataPedido`.
- O Worker cria o schema na inicialização (com retentativas). Para usar migrations:
  `dotnet ef migrations add InitialCreate -p src/OrderTracking.Infrastructure -s src/OrderTracking.Worker`
  — o inicializador detecta as migrations e passa a usar `Migrate()` automaticamente.

**Cache (MongoDB)**
- Padrão *cache-aside* com índice **TTL** (padrão 60 min, configurável em `Mongo:TtlMinutes`).
- O cache é **opcional**: se o MongoDB estiver fora, a API loga um warning e segue pelo SQL Server
  (timeouts curtos de 3s; health check reporta `Degraded`, não `Unhealthy`).

**Observabilidade**
- **Serilog** para logging estruturado: texto legível em Development, JSON compacto (CLEF) no Docker,
  enriquecido com `Application`, `Environment` e `OrderId` (TraceId/SpanId capturados automaticamente); `UseSerilogRequestLogging` gera um log por requisição.
  Os logs também são enviados via OTLP (sink `Serilog.Sinks.OpenTelemetry`) e ficam correlacionados aos traces.
- **OpenTelemetry** para traces e métricas, exportados via OTLP (Aspire Dashboard no compose;
  troque `OTEL_EXPORTER_OTLP_ENDPOINT` para usar Jaeger, Grafana/Prometheus, Datadog etc.).
- **Trace distribuído** atravessando a fila: a API injeta o header W3C `traceparent` na mensagem e o Worker continua o mesmo trace.
  No dashboard dá para ver `POST /orders → orders publish → orders process` como um único trace.
- Métricas de negócio: `orders.received`, `orders.processed`, `orders.duplicated`, `orders.failed`,
  `orders.cache.hits`, `orders.cache.misses`, `orders.processing.duration`.
- Health checks em `/health` (SQL Server, MongoDB, RabbitMQ) e `/alive`.

**Demonstração dos logs e métricas**
1. `docker compose up --build` e cadastre alguns pedidos em http://localhost:3000.
2. Abra o **Aspire Dashboard** em http://localhost:18888:
   - *Structured logs*: logs do Serilog de `orders-api`, `orders-worker` e `orders-web`, filtráveis por propriedade (ex.: `OrderId`);
   - *Traces*: o trace `POST /orders` atravessando a fila até `orders process` no Worker;
   - *Metrics*: `orders.received`, `orders.processed`, `orders.cache.hits`, latência HTTP, runtime .NET.
3. Logs em JSON no terminal: `docker compose logs -f api worker`.
4. Fila e DLQ no RabbitMQ Management: http://localhost:15672.

**Frontend (Blazor)**
- Lista de pedidos, formulário com validação (client + mensagens de validação da API) e tela de detalhes.
- A tela de detalhes atualiza automaticamente enquanto o pedido está **Na fila**, mostrando quando passa a **Processado**.
- `HttpClient` tipado com `AddStandardResilienceHandler` (retry, timeout, circuit breaker).

**Qualidade**
- Camadas separadas (Domain / Application / Infrastructure / hosts), injeção de dependência, `TimeProvider` para testabilidade.
- Validação com resposta `ValidationProblem` (RFC 7807).
- **Tratamento de exceções** centralizado (`GlobalExceptionHandler` / `IExceptionHandler`): broker fora → **503** com `Retry-After`;
  erro inesperado → **500**; sempre `ProblemDetails` com `traceId` e sem vazar detalhes internos. Falhas de infraestrutura
  são traduzidas para exceções de aplicação (`MessagingUnavailableException`), mantendo a API desacoplada do RabbitMQ.
- No Worker: mensagem inválida → DLQ; erro transitório → nova tentativa; cache fora → não interrompe o processamento.
- SOLID: cada classe com uma responsabilidade; casos de uso dependem de abstrações (`IOrderRepository`, `IOrderCache`,
  `IOrderPublisher`), trocáveis por fakes nos testes ou por outro broker/banco sem alterar a aplicação.
- Central Package Management (`Directory.Packages.props`).

## CI/CD (Azure DevOps)

`azure-pipelines.yml` define três estágios:

1. **Build & Test** (todo push/PR): `dotnet restore/build/test`, publica resultados dos testes e cobertura de código.
2. **Docker** (branch `main`): build e push das imagens `orders-api`, `orders-worker` e `orders-web` no Azure Container Registry.
3. **Deploy** (branch `main`): `az containerapp update` em cada Azure Container App, no environment `production`
   (permite aprovação manual).

Antes de rodar, crie no Azure DevOps as service connections (`acr-connection`, `azure-connection`) e ajuste as variáveis
do topo do arquivo (registry, resource group e nomes dos Container Apps).
