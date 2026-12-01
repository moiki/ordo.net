using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ordo.Inventory.Infrastructure.Persistence;
using Shouldly;
using Xunit;

namespace Ordo.Inventory.IntegrationTests;

public sealed class InventoryConcurrencyIntegrationTests : IClassFixture<PostgresContainerFixture>, IClassFixture<RabbitMqContainerFixture>
{
    private readonly PostgresContainerFixture _postgres;
    private readonly RabbitMqContainerFixture _rabbitMq;

    public InventoryConcurrencyIntegrationTests(PostgresContainerFixture postgres, RabbitMqContainerFixture rabbitMq)
    {
        _postgres = postgres;
        _rabbitMq = rabbitMq;
    }

    [Fact]
    public async Task Two_simultaneous_orders_for_last_unit_should_result_in_exactly_one_reserved_and_one_rejected()
    {
        string suffix = Guid.NewGuid().ToString("N");
        string ordersDb = $"orders_{suffix}";
        string inventoryDb = $"inventory_{suffix}";
        Dictionary<string, string?> settings = IntegrationSettings.Common(
            _postgres.ConnectionString,
            _rabbitMq.ConnectionString,
            exchangeName: $"ordo.tests.{suffix}",
            ordersDb: ordersDb,
            inventoryDb: inventoryDb);

        await IntegrationSettings.EnsureDatabasesAsync(_postgres.ConnectionString, ordersDb, inventoryDb);
        await using InventoryApiFactory inventoryFactory = new(settings);
        using HttpClient inventoryClient = inventoryFactory.CreateClient();
        await WaitReadyAsync(inventoryClient);

        var productId = Guid.NewGuid();
        using HttpResponseMessage stockResponse = await inventoryClient.PutAsJsonAsync($"/inventory/stock/{productId}", new { quantity = 1 });
        stockResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Two different orders competing for the last unit. We call the Inventory DB through the app's handler path by
        // simulating concurrent reservation requests at the infrastructure level using real DbContexts and xmin concurrency.
        var orderA = Guid.NewGuid();
        var orderB = Guid.NewGuid();

        using Barrier barrier = new(2);
        Task<bool> t1 = TryReserveAsync(settings, inventoryDb, orderA, productId, barrier);
        Task<bool> t2 = TryReserveAsync(settings, inventoryDb, orderB, productId, barrier);
        bool[] results = await Task.WhenAll(t1, t2);

        results.Count(r => r).ShouldBe(1);
        results.Count(r => !r).ShouldBe(1);

        await using InventoryDbContext db = CreateInventoryContext(settings, inventoryDb);
        List<Ordo.Inventory.Domain.Reservation> reservations = await db.Reservations.AsNoTracking().Where(r => r.OrderId == orderA || r.OrderId == orderB).ToListAsync();
        reservations.Count.ShouldBe(2);
        reservations.Count(r => r.Status == Ordo.Inventory.Domain.ReservationStatus.Reserved).ShouldBe(1);
        reservations.Count(r => r.Status == Ordo.Inventory.Domain.ReservationStatus.Rejected).ShouldBe(1);

        Ordo.Inventory.Domain.StockItem stock = await db.StockItems.AsNoTracking().SingleAsync(s => s.Id == productId);
        stock.AvailableQuantity.ShouldBe(0);
    }

    private static async Task<bool> TryReserveAsync(Dictionary<string, string?> settings, string inventoryDb, Guid orderId, Guid productId, Barrier barrier)
    {
        await using InventoryDbContext db = CreateInventoryContext(settings, inventoryDb);
        Ordo.Inventory.Domain.StockItem stock = await db.StockItems.SingleAsync(s => s.Id == productId);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Ordo.Inventory.Domain.ReservationLine[] lines = [new Ordo.Inventory.Domain.ReservationLine(productId, 1)];

        if (stock.AvailableQuantity < 1)
        {
            var rejected = Ordo.Inventory.Domain.Reservation.Reject(
                orderId, Guid.NewGuid(), "Insufficient stock.", [productId], 1000L, "USD", now);
            db.Reservations.Add(rejected);
            await db.SaveChangesAsync();
            return false;
        }

        stock.Reserve(1);
        var reserved = Ordo.Inventory.Domain.Reservation.Reserve(
            orderId, Guid.NewGuid(), lines, 1000L, "USD", now);
        db.Reservations.Add(reserved);
        barrier.SignalAndWait(TimeSpan.FromSeconds(10)); // force real concurrent SaveChanges against same xmin

        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            var rejected = Ordo.Inventory.Domain.Reservation.Reject(
                orderId, Guid.NewGuid(), "Concurrency conflict.", [productId], 1000L, "USD", DateTimeOffset.UtcNow);
            db.Reservations.Add(rejected);
            await db.SaveChangesAsync();
            return false;
        }
    }

    private static InventoryDbContext CreateInventoryContext(Dictionary<string, string?> settings, string inventoryDb)
    {
        string conn = settings["ConnectionStrings:Inventory"]!;
        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(conn)
            .Options;
        return new InventoryDbContext(options);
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
}
