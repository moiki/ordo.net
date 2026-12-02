using System.Text;
using System.Text.Json;
using Ordo.BuildingBlocks.Messaging.Abstractions;
using Ordo.BuildingBlocks.Messaging.EfCore;
using Ordo.BuildingBlocks.Messaging.RabbitMq;
using Ordo.Contracts.Orders;
using RabbitMQ.Client;
using Shouldly;
using Xunit;

namespace Ordo.Messaging.EfCore.Tests;

public sealed class OutboxRelayRabbitMqTests :
    IClassFixture<PostgresContainerFixture>,
    IClassFixture<RabbitMqContainerFixture>
{
    private const string OrderCreatedWireType = "orders.order-created.v1";
    private readonly PostgresContainerFixture _postgres;
    private readonly RabbitMqContainerFixture _rabbit;

    public OutboxRelayRabbitMqTests(PostgresContainerFixture postgres, RabbitMqContainerFixture rabbit)
    {
        _postgres = postgres;
        _rabbit = rabbit;
    }

    [Fact]
    public async Task Pending_row_should_be_delivered_once_the_broker_comes_back()
    {
        var brokerOptions = new RabbitMqOptions
        {
            ConnectionString = _rabbit.ConnectionString,
            ExchangeName = $"ordo.tests.{Guid.NewGuid():N}"
        };
        await using var connection = new RabbitMqConnection(brokerOptions);
        await using var publisher = new RabbitMqBrokerPublisher(connection, brokerOptions);
        await using OutboxTestHarness harness = await OutboxTestHarness.CreateAsync(
            _postgres.Container.GetConnectionString(),
            publisher,
            new OutboxOptions { MaxAttempts = 100 });
        OrderCreatedV1 integrationEvent = await harness.SeedOrderCreatedAsync();
        OutboxBatchProcessor processor = harness.CreateBatchProcessor();
        string queue = $"tests.outbox.{Guid.NewGuid():N}";

        // Stop the broker application instead of the container: the endpoint (host and port) stays
        // stable, so this exercises the adapter reconnecting the cached connection/channel.
        await _rabbit.Container.ExecAsync(["rabbitmqctl", "stop_app"]);

        (await processor.ProcessBatchAsync(CancellationToken.None)).ShouldBe(0);
        OutboxMessage pending = await harness.ReadOutboxMessageAsync(integrationEvent.EventId);
        pending.ProcessedOnUtc.ShouldBeNull();
        pending.DeadLetteredOnUtc.ShouldBeNull();
        pending.Attempts.ShouldBe(1);
        pending.LastError.ShouldNotBeNull();

        await _rabbit.Container.ExecAsync(["rabbitmqctl", "start_app"]);
        await DeclareQueueAsync(connection, brokerOptions.ExchangeName, queue);

        int published = await PollUntilDeliveredAsync(processor);
        published.ShouldBe(1);

        await using IChannel channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(false, false, null, null),
            CancellationToken.None);
        BasicGetResult? received = await channel.BasicGetAsync(queue, autoAck: true, CancellationToken.None);
        received.ShouldNotBeNull();

        IntegrationEventEnvelope envelope = RabbitMqEnvelopeHeaders.FromProperties(received.BasicProperties);
        envelope.MessageId.ShouldBe(integrationEvent.EventId);
        envelope.Type.ShouldBe(OrderCreatedWireType);
        envelope.TraceParent.ShouldBe(harness.SeedTraceParent);

        // jsonb does not preserve JSON member order, so compare the documents, not the strings.
        using var expectedBody = JsonDocument.Parse(MessagingJson.Serialize(integrationEvent));
        using var receivedBody = JsonDocument.Parse(Encoding.UTF8.GetString(received.Body.ToArray()));
        JsonElement.DeepEquals(receivedBody.RootElement, expectedBody.RootElement).ShouldBeTrue();

        OutboxMessage delivered = await harness.ReadOutboxMessageAsync(integrationEvent.EventId);
        delivered.ProcessedOnUtc.ShouldNotBeNull();
        delivered.DeadLetteredOnUtc.ShouldBeNull();
    }

    private static async Task DeclareQueueAsync(
        RabbitMqConnection connection,
        string exchangeName,
        string queue)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Exception? lastError = null;
        try
        {
            while (true)
            {
                try
                {
                    await using IChannel channel = await connection.CreateChannelAsync(
                        new CreateChannelOptions(false, false, null, null),
                        timeout.Token);
                    await RabbitMqTopology.DeclareExchangeAsync(channel, exchangeName, timeout.Token);
                    await channel.QueueDeclareAsync(
                        queue: queue,
                        durable: true,
                        exclusive: false,
                        autoDelete: false,
                        arguments: null,
                        cancellationToken: timeout.Token);
                    await channel.QueueBindAsync(
                        queue: queue,
                        exchange: exchangeName,
                        routingKey: OrderCreatedWireType,
                        arguments: null,
                        cancellationToken: timeout.Token);
                    return;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    lastError = exception;
                    await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
                }
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException($"Broker did not become ready. Last error: {lastError}", lastError);
        }
    }

    private static async Task<int> PollUntilDeliveredAsync(OutboxBatchProcessor processor)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        while (true)
        {
            int published = await processor.ProcessBatchAsync(timeout.Token);
            if (published > 0)
            {
                return published;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
        }
    }
}
