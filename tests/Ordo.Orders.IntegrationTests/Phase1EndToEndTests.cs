using System.Net;
using System.Net.Http.Json;
using Shouldly;
using Xunit;

namespace Ordo.Orders.IntegrationTests;

[Collection("Phase1Integration")]
public sealed class Phase1EndToEndTests : IClassFixture<PostgresContainerFixture>, IClassFixture<RabbitMqContainerFixture>
{
    private readonly PostgresContainerFixture _postgres;
    private readonly RabbitMqContainerFixture _rabbitMq;

    public Phase1EndToEndTests(PostgresContainerFixture postgres, RabbitMqContainerFixture rabbitMq)
    {
        _postgres = postgres;
        _rabbitMq = rabbitMq;
    }

    [Fact]
    public async Task Create_stock_then_create_order_should_eventually_reach_awaiting_payment()
    {
        string suffix = Guid.NewGuid().ToString("N");
        Dictionary<string, string?> settings = IntegrationSettings.Common(
            _postgres.ConnectionString,
            _rabbitMq.ConnectionString,
            exchangeName: $"ordo.tests.{suffix}",
            ordersDb: $"orders_{suffix}",
            inventoryDb: $"inventory_{suffix}");

        await IntegrationSettings.EnsureDatabasesAsync(_postgres.ConnectionString, $"orders_{suffix}", $"inventory_{suffix}");
        await using InventoryApiFactory inventoryFactory = new(settings);
        await using OrdersApiFactory ordersFactory = new(settings);
        using HttpClient inventoryClient = inventoryFactory.CreateClient();
        using HttpClient ordersClient = ordersFactory.CreateClient();
        await WaitReadyAsync(inventoryClient);
        await WaitReadyAsync(ordersClient);

        var productId = Guid.NewGuid();
        using HttpResponseMessage stockResponse = await inventoryClient.PutAsJsonAsync($"/inventory/stock/{productId}", new { quantity = 10 });
        stockResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        var request = new
        {
            customerId = Guid.NewGuid(),
            currency = "USD",
            lines = new[] { new { productId, quantity = 2, unitPriceMinor = 1500L } }
        };

        using HttpResponseMessage post = await ordersClient.PostAsJsonAsync("/orders", request);
        post.StatusCode.ShouldBe(HttpStatusCode.Created);
        OrderResponse created = await post.Content.ReadRequiredJsonAsync<OrderResponse>();

        OrderResponse final = await Polling.UntilAsync(
            async () => await GetOrderAsync(ordersClient, created.Id),
            order => order.Status == 1, // AwaitingPayment
            timeout: TimeSpan.FromSeconds(30));

        final.Status.ShouldBe(1);
    }

    [Fact]
    public async Task Create_order_exceeding_stock_should_eventually_reach_cancelled()
    {
        string suffix = Guid.NewGuid().ToString("N");
        Dictionary<string, string?> settings = IntegrationSettings.Common(
            _postgres.ConnectionString,
            _rabbitMq.ConnectionString,
            exchangeName: $"ordo.tests.{suffix}",
            ordersDb: $"orders_{suffix}",
            inventoryDb: $"inventory_{suffix}");

        await IntegrationSettings.EnsureDatabasesAsync(_postgres.ConnectionString, $"orders_{suffix}", $"inventory_{suffix}");
        await using InventoryApiFactory inventoryFactory = new(settings);
        await using OrdersApiFactory ordersFactory = new(settings);
        using HttpClient inventoryClient = inventoryFactory.CreateClient();
        using HttpClient ordersClient = ordersFactory.CreateClient();
        await WaitReadyAsync(inventoryClient);
        await WaitReadyAsync(ordersClient);

        var productId = Guid.NewGuid();
        using HttpResponseMessage stockResponse = await inventoryClient.PutAsJsonAsync($"/inventory/stock/{productId}", new { quantity = 1 });
        stockResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        var request = new
        {
            customerId = Guid.NewGuid(),
            currency = "USD",
            lines = new[] { new { productId, quantity = 2, unitPriceMinor = 1500L } }
        };

        using HttpResponseMessage post = await ordersClient.PostAsJsonAsync("/orders", request);
        post.StatusCode.ShouldBe(HttpStatusCode.Created);
        OrderResponse created = await post.Content.ReadRequiredJsonAsync<OrderResponse>();

        OrderResponse final = await Polling.UntilAsync(
            async () => await GetOrderAsync(ordersClient, created.Id),
            order => order.Status == 3, // Cancelled
            timeout: TimeSpan.FromSeconds(30));

        final.Status.ShouldBe(3);
    }

    private static async Task<OrderResponse> GetOrderAsync(HttpClient client, Guid id)
    {
        using HttpResponseMessage response = await client.GetAsync($"/orders/{id}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadRequiredJsonAsync<OrderResponse>();
    }

    private static async Task WaitReadyAsync(HttpClient client)
    {
        await Polling.UntilAsync(
            async () =>
            {
                using HttpResponseMessage response = await client.GetAsync("/health/ready");
                return response.StatusCode;
            },
            status => status == HttpStatusCode.OK,
            timeout: TimeSpan.FromSeconds(30));
    }

    private sealed record OrderResponse(
        Guid Id,
        Guid CustomerId,
        int Status,
        long TotalMinor,
        string Currency,
        string? CancellationReason,
        object? Lines);
}

[CollectionDefinition("Phase1Integration", DisableParallelization = true)]
public sealed class Phase1IntegrationCollection;
