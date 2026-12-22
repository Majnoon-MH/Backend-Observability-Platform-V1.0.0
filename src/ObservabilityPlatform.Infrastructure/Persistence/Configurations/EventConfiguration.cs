using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Domain.Sources;

namespace ObservabilityPlatform.Infrastructure.Persistence.Configurations;

internal sealed class EventConfiguration : IEntityTypeConfiguration<Event>
{
    /// <summary>
    /// Shadow column for the "longest first" order (D-050): the duration, or -1 for events without one, which then come
    /// last. Stored, because PostgreSQL can't index a virtual generated column.
    /// </summary>
    public const string DurationSort = "DurationSort";

    public void Configure(EntityTypeBuilder<Event> builder)
    {
        builder.ToTable("events", table =>
        {
            table.HasCheckConstraint("ck_events_severity", ModelConversions.EnumCheck<Severity>("severity"));
            table.HasCheckConstraint("ck_events_error_category", ModelConversions.EnumCheck<ErrorCategory>("error_category"));
            table.HasCheckConstraint("ck_events_http_status", $"http_status BETWEEN {Event.MinHttpStatus} AND {Event.MaxHttpStatus}");

            // NaN sorts above Infinity in PostgreSQL, so this also rejects NaN.
            table.HasCheckConstraint("ck_events_duration_ms", "duration_ms >= 0 AND duration_ms < 'Infinity'::double precision");
            table.HasCheckConstraint("ck_events_redaction_count", "redaction_count >= 0");
            table.HasCheckConstraint("ck_events_exception_fingerprint", "(exception_type IS NULL) = (fingerprint IS NULL)");
            table.HasCheckConstraint("ck_events_incident_fingerprint", "incident_id IS NULL OR fingerprint IS NOT NULL");
            table.HasCheckConstraint("ck_events_fingerprint_format", "fingerprint ~ '^[0-9a-f]{64}$'");
        });

        builder.HasKey(occurrence => occurrence.Id);
        builder.Property(occurrence => occurrence.Id).ValueGeneratedNever();
        builder.Property(occurrence => occurrence.ClientEventId)
            .HasConversion(ModelConversions.ClientEventId).HasMaxLength(ClientEventId.MaxLength).IsRequired();
        builder.Property(occurrence => occurrence.Severity).HasConversion<short>();
        builder.Property(occurrence => occurrence.Environment)
            .HasConversion(ModelConversions.EnvironmentName).HasMaxLength(EnvironmentName.MaxLength).IsRequired();
        builder.Property(occurrence => occurrence.Endpoint).HasConversion((ValueConverter)ModelConversions.Endpoint).HasMaxLength(Endpoint.MaxLength);
        builder.Property(occurrence => occurrence.HttpStatus).HasConversion<short?>();
        builder.Property(occurrence => occurrence.Message).HasMaxLength(Event.MessageMaxLength);
        builder.Property<double>(DurationSort).HasComputedColumnSql("COALESCE(duration_ms, -1)", stored: true);
        builder.Property(occurrence => occurrence.ErrorCategory).HasConversion<short?>();
        builder.ComplexProperty(occurrence => occurrence.Exception, exception =>
        {
            exception.Property(details => details.Type).HasColumnName("exception_type")
                .HasMaxLength(ExceptionDetails.TypeMaxLength).IsRequired();
            exception.Property(details => details.Message).HasColumnName("exception_message").HasMaxLength(ExceptionDetails.MessageMaxLength);
            exception.Property(details => details.StackTrace).HasColumnName("exception_stack").HasMaxLength(ExceptionDetails.StackTraceMaxLength);
            exception.Property(details => details.Location).HasColumnName("exception_location").HasMaxLength(StackFrames.MaxLength);
        });
        builder.Property(occurrence => occurrence.Fingerprint).HasConversion((ValueConverter)ModelConversions.Fingerprint).HasMaxLength(Fingerprint.Length);
        builder.Property(occurrence => occurrence.CorrelationId)
            .HasConversion((ValueConverter)ModelConversions.CorrelationId).HasMaxLength(CorrelationId.MaxLength);
        builder.Property(occurrence => occurrence.Attributes)
            .HasConversion(ModelConversions.Attributes, ModelConversions.AttributesComparer).HasColumnType("jsonb").IsRequired();

        builder.HasOne<Source>().WithMany().HasForeignKey(occurrence => occurrence.SourceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Incident>().WithMany().HasForeignKey(occurrence => occurrence.IncidentId).OnDelete(DeleteBehavior.Restrict);

        // Idempotency (D-011), then the search indexes (ARCHITECTURE section 6.1; D-050, D-068). Each index of a filter also
        // holds the other filters and both sort keys, so a combination of filters is answered without reading events that
        // don't match: at ten million events that was the difference between 30 seconds and well under one.
        builder.HasIndex(occurrence => new { occurrence.SourceId, occurrence.ClientEventId }).IsUnique();
        builder.HasIndex(occurrence => new { occurrence.OccurredAt, occurrence.Id }).IsDescending(true, true)
            .IncludeProperties(nameof(Event.SourceId));
        builder.HasIndex(occurrence => new { occurrence.SourceId, occurrence.OccurredAt, occurrence.Id }).IsDescending(false, true, true);

        // Without Information, which is most of the events: listing those is fast through the time index.
        builder.HasIndex(occurrence => new { occurrence.Severity, occurrence.OccurredAt })
            .IsDescending(false, true).HasFilter("severity >= 1")
            .IncludeProperties(nameof(Event.Id), nameof(Event.SourceId), DurationSort, nameof(Event.ErrorCategory));
        builder.HasIndex(occurrence => new { occurrence.ErrorCategory, occurrence.OccurredAt })
            .IsDescending(false, true).HasFilter("error_category IS NOT NULL")
            .IncludeProperties(nameof(Event.Id), nameof(Event.SourceId), DurationSort, nameof(Event.Severity));
        builder.HasIndex(occurrence => new { occurrence.Endpoint, occurrence.OccurredAt })
            .IsDescending(false, true).HasFilter("endpoint IS NOT NULL")
            .IncludeProperties(nameof(Event.Id), nameof(Event.SourceId), DurationSort, nameof(Event.Severity), nameof(Event.ErrorCategory));
        builder.HasIndex(DurationSort, nameof(Event.OccurredAt), nameof(Event.Id)).IsDescending(true, true, true)
            .IncludeProperties(nameof(Event.SourceId), nameof(Event.Severity), nameof(Event.ErrorCategory));

        builder.HasIndex(occurrence => occurrence.CorrelationId).HasFilter("correlation_id IS NOT NULL");
        builder.HasIndex(occurrence => new { occurrence.IncidentId, occurrence.OccurredAt })
            .IsDescending(false, true).HasFilter("incident_id IS NOT NULL");
    }
}
