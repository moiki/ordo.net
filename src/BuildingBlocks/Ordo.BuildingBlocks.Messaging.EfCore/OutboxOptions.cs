namespace Ordo.BuildingBlocks.Messaging.EfCore;

/// <summary>Relay and retention settings. Configuration, never constants (docs/messaging.md §5).</summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public int BatchSize { get; set; } = 20;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    public int MaxAttempts { get; set; } = 10;

    public TimeSpan RetentionAge { get; set; } = TimeSpan.FromDays(7);

    public TimeSpan RetentionInterval { get; set; } = TimeSpan.FromHours(1);
}
