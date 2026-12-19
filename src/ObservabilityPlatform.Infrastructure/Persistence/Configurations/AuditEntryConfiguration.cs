using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ObservabilityPlatform.Domain.Audit;

namespace ObservabilityPlatform.Infrastructure.Persistence.Configurations;

/// <summary>
/// <c>audit_log</c> (D-017). The table is append-only: the initial migration adds triggers that reject UPDATE, DELETE
/// and TRUNCATE, and grants the application role only SELECT and INSERT.
/// </summary>
internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public const int ActionMaxLength = 64;

    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("audit_log", table =>
        {
            table.HasCheckConstraint("ck_audit_log_category", ModelConversions.EnumCheck<AuditCategory>("category"));
            table.HasCheckConstraint("ck_audit_log_actor_type", ModelConversions.EnumCheck<ActorType>("actor_type"));
            table.HasCheckConstraint("ck_audit_log_outcome", ModelConversions.EnumCheck<AuditOutcome>("outcome"));
            table.HasCheckConstraint("ck_audit_log_occurrence_count", "occurrence_count >= 1");
        });

        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedNever();
        builder.Property(entry => entry.Category).HasConversion<short>();
        builder.Property(entry => entry.Action).HasMaxLength(ActionMaxLength).IsRequired();
        builder.Property(entry => entry.ActorType).HasConversion<short>();
        builder.Property(entry => entry.ActorId).HasMaxLength(AuditActor.IdMaxLength);
        builder.Property(entry => entry.ActorDisplay).HasMaxLength(AuditActor.DisplayMaxLength);
        builder.Property(entry => entry.TargetType).HasMaxLength(AuditEntry.TargetTypeMaxLength);
        builder.Property(entry => entry.TargetId).HasMaxLength(AuditEntry.TargetIdMaxLength);
        builder.Property(entry => entry.Before).HasColumnType("jsonb");
        builder.Property(entry => entry.After).HasColumnType("jsonb");
        builder.Property(entry => entry.Note).HasMaxLength(AuditEntry.NoteMaxLength);
        builder.Property(entry => entry.Outcome).HasConversion<short>();
        builder.Property(entry => entry.CorrelationId).HasMaxLength(AuditEntry.CorrelationIdMaxLength);

        builder.HasIndex(entry => entry.OccurredAt).IsDescending();
        builder.HasIndex(entry => new { entry.Category, entry.OccurredAt }).IsDescending(false, true);
        builder.HasIndex(entry => new { entry.TargetType, entry.TargetId, entry.OccurredAt })
            .IsDescending(false, false, true).HasFilter("target_id IS NOT NULL");
        builder.HasIndex(entry => new { entry.ActorId, entry.OccurredAt }).IsDescending(false, true).HasFilter("actor_id IS NOT NULL");
    }
}
