using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ordo.BuildingBlocks.Messaging.Abstractions;
using Ordo.BuildingBlocks.Messaging.EfCore;
using Ordo.Contracts.Orders;
using Shouldly;
using Testcontainers.PostgreSql;
using Xunit;

namespace Ordo.Messaging.EfCore.Tests;

public sealed class EfCoreIntegrationEventPublisherTests : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _container;
    private TestOutboxDbContext _outbox = null!;

    public EfCoreIntegrationEventPublisherTests(PostgresContainerFixture postgres)
    {
        _container = postgres.Container;
    }

    public async Task InitializeAsync()
    {
        _outbox = CreateContext();
        await _outbox.Database.EnsureDeletedAsync();
        await _outbox.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync() => await _outbox.DisposeAsync();

    [Fact]
    public async Task PublishAsync_AddsPendingRowThatIsSavedWithTheBusinessChange()
    {
        OrderCreatedV1 integrationEvent = SampleEvent();
        var publisher = new EfCoreIntegrationEventPublisher(_outbox);

        await publisher.PublishAsync(integrationEvent, CancellationToken.None);

        _outbox.ChangeTracker.Entries<OutboxMessage>().Count().ShouldBe(1);

        // The publisher must not save on its own: the handler owns the transaction boundary.
        (await _outbox.OutboxMessages.AsNoTracking().CountAsync()).ShouldBe(0);

        await _outbox.SaveChangesAsync();

        await using TestOutboxDbContext verification = CreateContext();
        OutboxMessage stored = await verification.OutboxMessages.AsNoTracking().SingleAsync();
        stored.Id.ShouldBe(integrationEvent.EventId);
        stored.Type.ShouldBe(integrationEvent.EventType);
        using var expectedPayload = JsonDocument.Parse(MessagingJson.Serialize(integrationEvent));
        using var storedPayload = JsonDocument.Parse(stored.Payload);
        JsonElement.DeepEquals(storedPayload.RootElement, expectedPayload.RootElement).ShouldBeTrue();
        stored.OccurredOnUtc.ShouldBe(integrationEvent.OccurredAtUtc);
        stored.ProcessedOnUtc.ShouldBeNull();
        stored.DeadLetteredOnUtc.ShouldBeNull();
        stored.Attempts.ShouldBe(0);
        stored.LastError.ShouldBeNull();
    }

    [Fact]
    public async Task PublishAsync_StoresEnvelopeHeadersForTheRelay()
    {
        using var activity = new Activity("outbox-test");
        activity.Start();
        OrderCreatedV1 integrationEvent = SampleEvent();
        var publisher = new EfCoreIntegrationEventPublisher(_outbox);

        await publisher.PublishAsync(integrationEvent, CancellationToken.None);
        await _outbox.SaveChangesAsync();

        await using TestOutboxDbContext verification = CreateContext();
        OutboxMessage stored = await verification.OutboxMessages.AsNoTracking().SingleAsync();

        stored.Headers.ShouldNotBeNull();
        using var headers = JsonDocument.Parse(stored.Headers!);
        headers.RootElement.GetProperty("correlation_id").GetGuid().ShouldBe(integrationEvent.OrderId);
        headers.RootElement.GetProperty("partition_key").GetString().ShouldBe(integrationEvent.PartitionKey);
        headers.RootElement.GetProperty("traceparent").GetString().ShouldBe(activity.Id);
        headers.RootElement.GetProperty("causation_id").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    private TestOutboxDbContext CreateContext()
    {
        DbContextOptions<TestOutboxDbContext> options = new DbContextOptionsBuilder<TestOutboxDbContext>()
            .UseNpgsql(_container.GetConnectionString())
            .Options;
        return new TestOutboxDbContext(options);
    }

    private static OrderCreatedV1 SampleEvent() => new()
    {
        EventId = Guid.CreateVersion7(),
        OccurredAtUtc = new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.Zero),
        OrderId = Guid.CreateVersion7(),
        CustomerId = Guid.CreateVersion7(),
        Lines = [new OrderCreatedLineV1(Guid.CreateVersion7(), 2, 1500)],
        TotalMinor = 3000,
        Currency = "EUR"
    };
}
