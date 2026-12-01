extern alias InventoryApi;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Ordo.Inventory.Infrastructure.Persistence;
using Ordo.Orders.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Xunit;

namespace Ordo.Orders.IntegrationTests;

internal static class IntegrationSettings
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Dictionary<string, string?> Common(
        string postgresConnectionString,
        string rabbitConnectionString,
        string exchangeName,
        string ordersDb,
        string inventoryDb)
    {
        return new Dictionary<string, string?>
        {
            ["ConnectionStrings:Orders"] = WithDatabase(postgresConnectionString, ordersDb),
            ["ConnectionStrings:Inventory"] = WithDatabase(postgresConnectionString, inventoryDb),
            ["ConnectionStrings:RabbitMq"] = rabbitConnectionString,
            ["RabbitMq:ConnectionString"] = rabbitConnectionString,
            ["RabbitMq:ExchangeName"] = exchangeName
        };
    }

    public static string WithDatabase(string connectionString, string database)
    {
        NpgsqlConnectionStringBuilder builder = new(connectionString)
        {
            Database = database
        };
        return builder.ConnectionString;
    }

    public static async Task EnsureDatabasesAsync(string postgresConnectionString, string ordersDb, string inventoryDb)
    {
        await EnsureDatabaseAsync(postgresConnectionString, ordersDb);
        await EnsureDatabaseAsync(postgresConnectionString, inventoryDb);

        await using (OrdersDbContext orders = CreateOrdersContext(postgresConnectionString, ordersDb))
        {
            await orders.Database.MigrateAsync();
        }

        await using (InventoryDbContext inventory = CreateInventoryContext(postgresConnectionString, inventoryDb))
        {
            await inventory.Database.MigrateAsync();
        }
    }

    private static async Task EnsureDatabaseAsync(string postgresConnectionString, string database)
    {
        NpgsqlConnectionStringBuilder adminBuilder = new(postgresConnectionString) { Database = "postgres" };
        await using NpgsqlConnection connection = new(adminBuilder.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand exists = new("SELECT 1 FROM pg_database WHERE datname = @name", connection);
        exists.Parameters.AddWithValue("name", database);
        object? result = await exists.ExecuteScalarAsync();
        if (result is not null)
        {
            return;
        }

        await using NpgsqlCommand create = new($"CREATE DATABASE \"{database}\"", connection);
        await create.ExecuteNonQueryAsync();
    }

    private static OrdersDbContext CreateOrdersContext(string postgresConnectionString, string database)
    {
        DbContextOptions<OrdersDbContext> options = new DbContextOptionsBuilder<OrdersDbContext>()
            .UseNpgsql(WithDatabase(postgresConnectionString, database))
            .Options;
        return new OrdersDbContext(options);
    }

    private static InventoryDbContext CreateInventoryContext(string postgresConnectionString, string database)
    {
        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(WithDatabase(postgresConnectionString, database))
            .Options;
        return new InventoryDbContext(options);
    }
}

internal sealed class OrdersApiFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings;

    public OrdersApiFactory(Dictionary<string, string?> settings)
    {
        _settings = settings;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        foreach ((string key, string? value) in _settings)
        {
            if (value is not null)
            {
                builder.UseSetting(key, value);
            }
        }

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(_settings);
        });
        builder.ConfigureServices(services =>
        {
            services.AddProblemDetails(options =>
                options.CustomizeProblemDetails = ctx =>
                    ctx.ProblemDetails.Extensions["detail"] = ctx.Exception?.ToString());
        });
    }
}

internal sealed class InventoryApiFactory : WebApplicationFactory<InventoryApi::Program>
{
    private readonly Dictionary<string, string?> _settings;

    public InventoryApiFactory(Dictionary<string, string?> settings)
    {
        _settings = settings;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        foreach ((string key, string? value) in _settings)
        {
            if (value is not null)
            {
                builder.UseSetting(key, value);
            }
        }

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(_settings);
        });
        builder.ConfigureServices(services =>
        {
            services.AddProblemDetails(options =>
                options.CustomizeProblemDetails = ctx =>
                    ctx.ProblemDetails.Extensions["detail"] = ctx.Exception?.ToString());
        });
    }
}

internal static class HttpClientJsonExtensions
{
    public static async Task<T> ReadRequiredJsonAsync<T>(this HttpContent content, CancellationToken cancellationToken = default)
    {
        T? value = await content.ReadFromJsonAsync<T>(IntegrationSettings.Json, cancellationToken);
        return value ?? throw new InvalidOperationException($"Expected JSON payload for {typeof(T).Name}.");
    }
}

internal static class Polling
{
    public static async Task<T> UntilAsync<T>(
        Func<Task<T>> probe,
        Func<T, bool> predicate,
        TimeSpan? timeout = null,
        TimeSpan? interval = null,
        CancellationToken cancellationToken = default)
    {
        TimeSpan limit = timeout ?? TimeSpan.FromSeconds(30);
        TimeSpan delay = interval ?? TimeSpan.FromMilliseconds(250);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(limit);

        Exception? lastError = null;
        while (!cts.IsCancellationRequested)
        {
            try
            {
                T value = await probe();
                if (predicate(value))
                {
                    return value;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
            }

            await Task.Delay(delay, cts.Token);
        }

        throw new TimeoutException($"Condition not met within {limit}. Last error: {lastError?.Message}");
    }
}

public sealed class PostgresContainerFixture : IAsyncLifetime
{
    public PostgreSqlContainer Container { get; } = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("postgres")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public string ConnectionString => Container.GetConnectionString();

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}

public sealed class RabbitMqContainerFixture : IAsyncLifetime
{
    public RabbitMqContainer Container { get; } = new RabbitMqBuilder("rabbitmq:4.4.1-management-alpine").Build();

    public string ConnectionString => Container.GetConnectionString();

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}
