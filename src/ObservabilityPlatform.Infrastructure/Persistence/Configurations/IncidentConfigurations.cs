using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Domain.Sources;

namespace ObservabilityPlatform.Infrastructure.Persistence.Configurations;

internal sealed class IncidentConfiguration : IEntityTypeConfiguration<Incident>
{
    public void Configure(EntityTypeBuilder<Incident> builder)
    {
        builder.ToTable("incidents", table =>
        {
            table.HasCheckConstraint("ck_incidents_severity", ModelConversions.EnumCheck<Severity>("severity"));
            table.HasCheckConstraint("ck_incidents_status", ModelConversions.EnumCheck<IncidentStatus>("status"));
            table.HasCheckConstraint("ck_incidents_seen_period", "first_seen_at <= last_seen_at");
            table.HasCheckConstraint("ck_incidents_occurrence_count", "occurrence_count >= 1");
            table.HasCheckConstraint("ck_incidents_status_version", "status_version >= 1");
            table.HasCheckConstraint(
                "ck_incidents_occurrences_since_review", "occurrences_since_review >= 0 AND occurrences_since_review <= occurrence_count");
            table.HasCheckConstraint("ck_incidents_fingerprint_format", "fingerprint ~ '^[0-9a-f]{64}$'");
        });

        builder.HasKey(incident => incident.Id);
        builder.Property(incident => incident.Id).ValueGeneratedNever();
        builder.Property(incident => incident.Environment)
            .HasConversion(ModelConversions.EnvironmentName).HasMaxLength(EnvironmentName.MaxLength).IsRequired();
        builder.Property(incident => incident.Fingerprint)
            .HasConversion(ModelConversions.Fingerprint).HasMaxLength(Fingerprint.Length).IsRequired();
        builder.Property(incident => incident.Title).HasMaxLength(IncidentSignature.TitleMaxLength).IsRequired();
        builder.Property(incident => incident.ExceptionType).HasMaxLength(ExceptionTypeName.MaxLength).IsRequired();
        builder.Property(incident => incident.Location).HasMaxLength(StackFrames.MaxLength);
        builder.Property(incident => incident.Endpoint).HasConversion((ValueConverter)ModelConversions.Endpoint).HasMaxLength(Endpoint.MaxLength);
        builder.Property(incident => incident.Severity).HasConversion<short>();
        builder.Property(incident => incident.Status).HasConversion<short>();

        // Optimistic concurrency for status changes only; ingestion's counter updates don't touch it (ARCHITECTURE 7.4).
        builder.Property(incident => incident.StatusVersion).IsConcurrencyToken();

        builder.HasOne<Source>().WithMany().HasForeignKey(incident => incident.SourceId).OnDelete(DeleteBehavior.Restrict);

        // The incident key (ARCHITECTURE section 7.2) and the initial list indexes.
        builder.HasIndex(incident => new { incident.SourceId, incident.Environment, incident.Fingerprint }).IsUnique();
        builder.HasIndex(incident => incident.LastSeenAt).IsDescending();
        builder.HasIndex(incident => new { incident.Status, incident.LastSeenAt }).IsDescending(false, true);
        builder.HasIndex(incident => new { incident.SourceId, incident.LastSeenAt }).IsDescending(false, true);
    }
}

internal sealed class IncidentStatusChangeConfiguration : IEntityTypeConfiguration<IncidentStatusChange>
{
    public void Configure(EntityTypeBuilder<IncidentStatusChange> builder)
    {
        builder.ToTable("incident_status_changes", table =>
        {
            table.HasCheckConstraint("ck_incident_status_changes_from_status", ModelConversions.EnumCheck<IncidentStatus>("from_status"));
            table.HasCheckConstraint("ck_incident_status_changes_to_status", ModelConversions.EnumCheck<IncidentStatus>("to_status"));
            table.HasCheckConstraint("ck_incident_status_changes_transition", "from_status <> to_status");
        });

        builder.HasKey(change => change.Id);
        builder.Property(change => change.Id).ValueGeneratedNever();
        builder.Property(change => change.FromStatus).HasConversion<short>();
        builder.Property(change => change.ToStatus).HasConversion<short>();
        builder.Property(change => change.ChangedByDisplay).HasMaxLength(PlatformUser.DisplayNameMaxLength).IsRequired();
        builder.Property(change => change.Note).HasMaxLength(Incident.NoteMaxLength);

        builder.HasOne<Incident>().WithMany().HasForeignKey(change => change.IncidentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(change => new { change.IncidentId, change.ChangedAt }).IsDescending(false, true);
    }
}
