using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using OrderTracking.Application.Abstractions;
using OrderTracking.Infrastructure.Cache;
using OrderTracking.Infrastructure.HealthChecks;
using OrderTracking.Infrastructure.Messaging;
using OrderTracking.Infrastructure.Persistence;

namespace OrderTracking.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // SQL Server
        var sqlConnection = configuration.GetConnectionString("SqlServer")
            ?? throw new InvalidOperationException("ConnectionStrings:SqlServer não configurada.");
        services.AddDbContext<OrdersDbContext>(options =>
            options.UseSqlServer(sqlConnection, sql => sql.EnableRetryOnFailure(maxRetryCount: 5)));
        services.AddScoped<IOrderRepository, OrderRepository>();

        // MongoDB (cache)
        services.Configure<MongoOptions>(configuration.GetSection(MongoOptions.SectionName));
        services.AddSingleton<IMongoClient>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<MongoOptions>>().Value;
            var settings = MongoClientSettings.FromConnectionString(options.ConnectionString);
            // Falha rápida: se o cache estiver fora, cai para o SQL Server sem travar a requisição.
            settings.ServerSelectionTimeout = TimeSpan.FromSeconds(3);
            settings.ConnectTimeout = TimeSpan.FromSeconds(3);
            return new MongoClient(settings);
        });
        services.AddSingleton<IOrderCache, MongoOrderCache>();
        services.AddHostedService<MongoIndexInitializer>();

        // RabbitMQ
        services.Configure<RabbitMqOptions>(configuration.GetSection(RabbitMqOptions.SectionName));
        services.AddSingleton<RabbitMqConnectionProvider>();
        services.AddSingleton<IOrderPublisher, RabbitMqOrderPublisher>();

        return services;
    }

    public static IHealthChecksBuilder AddInfrastructureHealthChecks(this IHealthChecksBuilder builder) =>
        builder
            .AddDbContextCheck<OrdersDbContext>("sqlserver", tags: ["ready"])
            .AddCheck<MongoHealthCheck>("mongodb", tags: ["ready"])
            .AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: ["ready"]);
}
