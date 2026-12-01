using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ordo.BuildingBlocks.Messaging.EfCore;

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");
        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(message => message.Type).HasColumnName("type").IsRequired();
        builder.Property(message => message.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
        builder.Property(message => message.Headers).HasColumnName("headers").HasColumnType("jsonb");
        builder.Property(message => message.OccurredOnUtc).HasColumnName("occurred_on_utc").IsRequired();
        builder.Property(message => message.ProcessedOnUtc).HasColumnName("processed_on_utc");
        builder.Property(message => message.DeadLetteredOnUtc).HasColumnName("dead_lettered_on_utc");
        builder.Property(message => message.Attempts).HasColumnName("attempts").HasDefaultValue(0).IsRequired();
        builder.Property(message => message.LastError).HasColumnName("last_error");

        builder.HasIndex(message => message.OccurredOnUtc)
            .HasDatabaseName("ix_outbox_pending")
            .HasFilter("processed_on_utc IS NULL AND dead_lettered_on_utc IS NULL");
    }
}
