using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ordo.BuildingBlocks.Messaging.Abstractions;
using Ordo.BuildingBlocks.Messaging.EfCore;
using Ordo.Contracts.Orders;

namespace Ordo.Messaging.EfCore.Tests;

internal sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => utcNow;
}

internal class RecordingBrokerPublisher : IBrokerPublisher
{
    private readonly List<OutboundMessage> _published = [];
    private int _attempts;

    public IReadOnlyList<OutboundMessage> Published
    {
        get
        {
            lock (_published)
            {
                return _published.ToArray();
            }
        }
    }

    public int Attempts => Volatile.Read(ref _attempts);

    public virtual Task PublishAsync(OutboundMessage message, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _attempts);
        lock (_published)
        {
            _published.Add(message);
        }

        return Task.CompletedTask;
    }
}

internal sealed class FailingBrokerPublisher(int failures) : IBrokerPublisher
{
    private readonly List<OutboundMessage> _published = [];
    private int _attempts;

    public int Attempts => Volatile.Read(ref _attempts);

    public IReadOnlyList<OutboundMessage> Published
    {
        get
        {
            lock (_published)
            {
                return _published.ToArray();
            }
        }
    }

    public Task PublishAsync(OutboundMessage message, CancellationToken cancellationToken)
    {
        int attempt = Interlocked.Increment(ref _attempts);
        if (attempt <= failures)
        {
            throw new InvalidOperationException("broker unavailable");
        }

        lock (_published)
        {
            _published.Add(message);
        }

        return Task.CompletedTask;
    }
}

internal sealed class BlockingBrokerPublisher : RecordingBrokerPublisher
{
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Started => _started.Task;

    public override async Task PublishAsync(OutboundMessage message, CancellationToken cancellationToken)
    {
        _started.TrySetResult();
        await _release.Task.WaitAsync(cancellationToken);
        await base.PublishAsync(message, cancellationToken);
    }

    public void Release() => _release.TrySetResult();
}

internal sealed class OutboxTestHarness : IAsyncDisposable
{
    private readonly ServiceProvider _provider;

    private OutboxTestHarness(
        ServiceProvider provider,
        IBrokerPublisher broker,
        OutboxOptions options,
        TimeProvider timeProvider)
    {
        _provider = provider;
        Broker = broker;
        Options = options;
        TimeProvider = timeProvider;
    }

    public IBrokerPublisher Broker { get; }

    public OutboxOptions Options { get; }

    public TimeProvider TimeProvider { get; }

    public string? SeedTraceParent { get; private set; }

    public static async Task<OutboxTestHarness> CreateAsync(
        string connectionString,
        IBrokerPublisher broker,
        OutboxOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        await using (TestOutboxDbContext context = CreateContext(connectionString))
        {
            await context.Database.EnsureDeletedAsync();
            await context.Database.EnsureCreatedAsync();
        }

        var services = new ServiceCollection();
        services.AddDbContext<TestOutboxDbContext>(builder => builder.UseNpgsql(connectionString));
        services.AddScoped<IOutboxDbContext>(provider => provider.GetRequiredService<TestOutboxDbContext>());

        return new OutboxTestHarness(
            services.BuildServiceProvider(),
            broker,
            options ?? new OutboxOptions(),
            timeProvider ?? TimeProvider.System);
    }

    public OutboxBatchProcessor CreateBatchProcessor() =>
        new(
            _provider.GetRequiredService<IServiceScopeFactory>(),
            Broker,
            TimeProvider,
            OptionsValue(),
            NullLogger<OutboxBatchProcessor>.Instance);

    public OutboxRetentionProcessor CreateRetentionProcessor() =>
        new(
            _provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider,
            OptionsValue(),
            NullLogger<OutboxRetentionProcessor>.Instance);

    public async Task<OrderCreatedV1> SeedOrderCreatedAsync()
    {
        OrderCreatedV1 integrationEvent = SampleEvent();

        await using AsyncServiceScope scope = _provider.CreateAsyncScope();
        TestOutboxDbContext context = scope.ServiceProvider.GetRequiredService<TestOutboxDbContext>();

        using var activity = new Activity("outbox-seed");
        activity.Start();
        await new EfCoreIntegrationEventPublisher(context).PublishAsync(integrationEvent, CancellationToken.None);
        SeedTraceParent = activity.Id;

        await context.SaveChangesAsync();
        return integrationEvent;
    }

    public async Task AddOutboxMessageAsync(OutboxMessage message)
    {
        await using AsyncServiceScope scope = _provider.CreateAsyncScope();
        TestOutboxDbContext context = scope.ServiceProvider.GetRequiredService<TestOutboxDbContext>();
        context.OutboxMessages.Add(message);
        await context.SaveChangesAsync();
    }

    public async Task<OutboxMessage> ReadOutboxMessageAsync(Guid id)
    {
        await using AsyncServiceScope scope = _provider.CreateAsyncScope();
        TestOutboxDbContext context = scope.ServiceProvider.GetRequiredService<TestOutboxDbContext>();
        return await context.OutboxMessages.AsNoTracking().SingleAsync(message => message.Id == id);
    }

    public async Task<IReadOnlyList<OutboxMessage>> ReadAllOutboxMessagesAsync()
    {
        await using AsyncServiceScope scope = _provider.CreateAsyncScope();
        TestOutboxDbContext context = scope.ServiceProvider.GetRequiredService<TestOutboxDbContext>();
        return await context.OutboxMessages.AsNoTracking().ToListAsync();
    }

    public async ValueTask DisposeAsync() => await _provider.DisposeAsync();

    public static OrderCreatedV1 SampleEvent() =>
        new()
        {
            EventId = Guid.CreateVersion7(),
            OccurredAtUtc = new DateTimeOffset(2026, 12, 2, 10, 30, 0, TimeSpan.Zero),
            OrderId = Guid.CreateVersion7(),
            CustomerId = Guid.CreateVersion7(),
            Lines = [new OrderCreatedLineV1(Guid.CreateVersion7(), 2, 1500)],
            TotalMinor = 3000,
            Currency = "EUR"
        };

    private IOptions<OutboxOptions> OptionsValue() => Microsoft.Extensions.Options.Options.Create(Options);

    private static TestOutboxDbContext CreateContext(string connectionString)
    {
        DbContextOptions<TestOutboxDbContext> options = new DbContextOptionsBuilder<TestOutboxDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new TestOutboxDbContext(options);
    }
}
