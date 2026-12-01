using System.Net;
using System.Net.Http.Json;
using Shouldly;
using Xunit;

namespace Ordo.Orders.IntegrationTests;

public sealed class OrdersApiIntegrationTests : IClassFixture<PostgresContainerFixture>, IClassFixture<RabbitMqContainerFixture>
{
    private readonly PostgresContainerFixture _postgres;
    private readonly RabbitMqContainerFixture _rabbitMq;

    public OrdersApiIntegrationTests(PostgresContainerFixture postgres, RabbitMqContainerFixture rabbitMq)
    {
        _postgres = postgres;
        _rabbitMq = rabbitMq;
    }

    [Fact]
    public async Task Post_orders_should_persist_and_get_orders_by_id()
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
        await using OrdersApiFactory factory = new(settings);
        using HttpClient inventoryClient = inventoryFactory.CreateClient();
        using HttpClient client = factory.CreateClient();
        await WaitReadyAsync(inventoryClient);
        await WaitReadyAsync(client);

        var request = new
        {
            customerId = Guid.NewGuid(),
            currency = "USD",
            lines = new[]
            {
                new { productId = Guid.NewGuid(), quantity = 2, unitPriceMinor = 1250L }
            }
        };

        using HttpResponseMessage post = await client.PostAsJsonAsync("/orders", request);
        string postBody = await post.Content.ReadAsStringAsync();
        post.StatusCode.ShouldBe(HttpStatusCode.Created, postBody);

        OrderResponse created = await post.Content.ReadRequiredJsonAsync<OrderResponse>();
        created.Id.ShouldNotBe(Guid.Empty);
        created.Status.ShouldBe(0); // Pending
        created.CustomerId.ShouldBe(request.customerId);
        created.Currency.ShouldBe("USD");
        created.Lines.ShouldBeNull(); // OrderDto has no Lines
        created.TotalMinor.ShouldBe(2500L);

        using HttpResponseMessage get = await client.GetAsync($"/orders/{created.Id}");
        get.StatusCode.ShouldBe(HttpStatusCode.OK);
        OrderResponse loaded = await get.Content.ReadRequiredJsonAsync<OrderResponse>();
        loaded.Id.ShouldBe(created.Id);
        loaded.Status.ShouldBe(0);
        loaded.TotalMinor.ShouldBe(2500L);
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
