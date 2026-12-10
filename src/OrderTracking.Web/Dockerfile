# Build a partir da raiz do repositório:  docker build -f src/OrderTracking.Web/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/OrderTracking.Web/OrderTracking.Web.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
# Pasta das chaves de Data Protection (montada como volume no docker-compose), gravável pelo usuário não-root.
RUN mkdir -p /keys && chown $APP_UID /keys
ENV ASPNETCORE_HTTP_PORTS=8080
ENV DataProtection__KeysPath=/keys
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "OrderTracking.Web.dll"]
