using System.Text.Json;
using Ordo.BuildingBlocks.Messaging.Abstractions;
using Ordo.BuildingBlocks.Messaging.EfCore;
using Ordo.Contracts.Orders;
using Shouldly;
using Xunit;

namespace Ordo.Messaging.EfCore.Tests;

public sealed class OutboxRelayTests : IClassFixture<PostgresContainerFixture>
{
    private readonly PostgresContainerFixture _postgres;

    public OutboxRelayTests(PostgresContainerFixture postgres)
    {
        _postgres = postgres;
    }

    [Fact]
    public async Task ProcessBatchAsync_should_publish_pending_row_and_mark_it_processed_once()
    {
        var broker = new RecordingBrokerPublisher();
        await using OutboxTestHarness harness = await OutboxTestHarness.CreateAsync(
            _postgres.Container.GetConnectionString(),
            broker);
        OrderCreatedV1 integrationEvent = await harness.SeedOrderCreatedAsync();
        OutboxBatchProcessor processor = harness.CreateBatchProcessor();

        int published = await processor.ProcessBatchAsync(CancellationToken.None);

        published.ShouldBe(1);
        OutboundMessage message = broker.Published.ShouldHaveSingleItem();
        message.Envelope.MessageId.ShouldBe(integrationEvent.EventId);
        message.Envelope.Type.ShouldBe(integrationEvent.EventType);
        message.Envelope.OccurredOnUtc.ShouldBe(integrationEvent.OccurredAtUtc);
        message.Envelope.CorrelationId.ShouldBe(integrationEvent.OrderId);
        message.Envelope.PartitionKey.ShouldBe(integrationEvent.PartitionKey);
        message.Envelope.TraceParent.ShouldBe(harness.SeedTraceParent);

        using var expectedBody = JsonDocument.Parse(MessagingJson.Serialize(integrationEvent));
        using var storedBody = JsonDocument.Parse(message.Body);
        JsonElement.DeepEquals(storedBody.RootElement, expectedBody.RootElement).ShouldBeTrue();

        OutboxMessage stored = await harness.ReadOutboxMessageAsync(integrationEvent.EventId);
        stored.ProcessedOnUtc.ShouldNotBeNull();
        stored.DeadLetteredOnUtc.ShouldBeNull();
        stored.Attempts.ShouldBe(0);

        (await processor.ProcessBatchAsync(CancellationToken.None)).ShouldBe(0);
        broker.Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task ProcessBatchAsync_should_keep_the_row_pending_while_the_broker_is_down_and_deliver_after_recovery()
    {
        var broker = new FailingBrokerPublisher(failures: 1);
        await using OutboxTestHarness harness = await OutboxTestHarness.CreateAsync(
            _postgres.Container.GetConnectionString(),
            broker);
        OrderCreatedV1 integrationEvent = await harness.SeedOrderCreatedAsync();
        OutboxBatchProcessor processor = harness.CreateBatchProcessor();

        (await processor.ProcessBatchAsync(CancellationToken.None)).ShouldBe(0);

        OutboxMessage failed = await harness.ReadOutboxMessageAsync(integrationEvent.EventId);
        failed.ProcessedOnUtc.ShouldBeNull();
        failed.DeadLetteredOnUtc.ShouldBeNull();
        failed.Attempts.ShouldBe(1);
        failed.LastError.ShouldNotBeNull();
        failed.LastError.ShouldContain("broker unavailable");
        broker.Published.ShouldBeEmpty();

        (await processor.ProcessBatchAsync(CancellationToken.None)).ShouldBe(1);

        OutboxMessage delivered = await harness.ReadOutboxMessageAsync(integrationEvent.EventId);
        delivered.ProcessedOnUtc.ShouldNotBeNull();
        delivered.DeadLetteredOnUtc.ShouldBeNull();
        delivered.Attempts.ShouldBe(1);
        broker.Published.ShouldHaveSingleItem().Envelope.MessageId.ShouldBe(integrationEvent.EventId);
    }

    [Fact]
    public async Task ProcessBatchAsync_should_dead_letter_after_max_attempts_and_stop_publishing()
    {
        var broker = new FailingBrokerPublisher(failures: int.MaxValue);
        await using OutboxTestHarness harness = await OutboxTestHarness.CreateAsync(
            _postgres.Container.GetConnectionString(),
            broker,
            new OutboxOptions { MaxAttempts = 2 });
        OrderCreatedV1 integrationEvent = await harness.SeedOrderCreatedAsync();
        OutboxBatchProcessor processor = harness.CreateBatchProcessor();

        (await processor.ProcessBatchAsync(CancellationToken.None)).ShouldBe(0);
        (await processor.ProcessBatchAsync(CancellationToken.None)).ShouldBe(0);

        OutboxMessage deadLettered = await harness.ReadOutboxMessageAsync(integrationEvent.EventId);
        deadLettered.Attempts.ShouldBe(2);
        deadLettered.ProcessedOnUtc.ShouldBeNull();
        deadLettered.DeadLetteredOnUtc.ShouldNotBeNull();
        deadLettered.LastError.ShouldNotBeNull();

        (await processor.ProcessBatchAsync(CancellationToken.None)).ShouldBe(0);
        broker.Attempts.ShouldBe(2);
    }

    [Fact]
    public async Task Two_processors_should_not_publish_the_same_pending_row()
    {
        var broker = new BlockingBrokerPublisher();
        await using OutboxTestHarness harness = await OutboxTestHarness.CreateAsync(
            _postgres.Container.GetConnectionString(),
            broker);
        await harness.SeedOrderCreatedAsync();
        OutboxBatchProcessor processor = harness.CreateBatchProcessor();

        Task<int> first = processor.ProcessBatchAsync(CancellationToken.None);
        await broker.Started;

        int second = await processor.ProcessBatchAsync(CancellationToken.None);
        second.ShouldBe(0);

        broker.Release();
        (await first).ShouldBe(1);
        broker.Published.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task PurgeAsync_should_delete_only_processed_rows_older_than_the_retention_age()
    {
        var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(now);
        var broker = new RecordingBrokerPublisher();
        await using OutboxTestHarness harness = await OutboxTestHarness.CreateAsync(
            _postgres.Container.GetConnectionString(),
            broker,
            new OutboxOptions { RetentionAge = TimeSpan.FromDays(7) },
            timeProvider);

        var oldProcessedId = Guid.CreateVersion7();
        var recentProcessedId = Guid.CreateVersion7();
        var pendingId = Guid.CreateVersion7();

        await harness.AddOutboxMessageAsync(Row(oldProcessedId, now - TimeSpan.FromDays(10), processedOnUtc: now - TimeSpan.FromDays(9)));
        await harness.AddOutboxMessageAsync(Row(recentProcessedId, now - TimeSpan.FromDays(2), processedOnUtc: now - TimeSpan.FromDays(2)));
        await harness.AddOutboxMessageAsync(Row(pendingId, now - TimeSpan.FromDays(20), processedOnUtc: null));

        int deleted = await harness.CreateRetentionProcessor().PurgeAsync(CancellationToken.None);

        deleted.ShouldBe(1);
        IReadOnlyList<OutboxMessage> remaining = await harness.ReadAllOutboxMessagesAsync();
        remaining.Select(message => message.Id).ShouldBe([recentProcessedId, pendingId], ignoreOrder: true);
    }

    private static OutboxMessage Row(
        Guid id,
        DateTimeOffset occurredOnUtc,
        DateTimeOffset? processedOnUtc) =>
        new()
        {
            Id = id,
            Type = "orders.order-created.v1",
            Payload = "{}",
            OccurredOnUtc = occurredOnUtc,
            ProcessedOnUtc = processedOnUtc
        };
}
