namespace Ordo.BuildingBlocks.Messaging.EfCore;

/// <summary>
/// A pending integration event stored in the same transaction as the business change. The relay
/// publishes it and then marks <see cref="ProcessedOnUtc"/>.
/// </summary>
public sealed class OutboxMessage
{
    public Guid Id { get; set; }

    public required string Type { get; set; }

    public required string Payload { get; set; }

    public string? Headers { get; set; }

    public DateTimeOffset OccurredOnUtc { get; set; }

    public DateTimeOffset? ProcessedOnUtc { get; set; }

    public DateTimeOffset? DeadLetteredOnUtc { get; set; }

    public int Attempts { get; set; }

    public string? LastError { get; set; }
}
