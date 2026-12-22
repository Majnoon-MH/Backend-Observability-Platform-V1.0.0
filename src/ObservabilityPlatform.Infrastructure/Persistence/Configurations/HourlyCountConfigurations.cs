using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Sources;
using ObservabilityPlatform.Infrastructure.Metrics;

namespace ObservabilityPlatform.Infrastructure.Persistence.Configurations;

internal sealed class HourlyEventCountConfiguration : IEntityTypeConfiguration<HourlyEventCount>
{
    public void Configure(EntityTypeBuilder<HourlyEventCount> builder)
    {
        builder.ToTable("event_hourly_counts", table =>
        {
            table.HasCheckConstraint("ck_event_hourly_counts_severity", ModelConversions.EnumCheck<Severity>("severity"));
            table.HasCheckConstraint("ck_event_hourly_counts_event_count", "event_count >= 1");
        });

        builder.HasKey(count => new { count.SourceId, count.Hour, count.Severity, count.Endpoint });
        builder.Property(count => count.Endpoint).HasMaxLength(Endpoint.MaxLength);
        builder.HasOne<Source>().WithMany().HasForeignKey(count => count.SourceId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class HourlyDurationCountConfiguration : IEntityTypeConfiguration<HourlyDurationCount>
{
    public void Configure(EntityTypeBuilder<HourlyDurationCount> builder)
    {
        builder.ToTable("event_hourly_durations", table =>
        {
            table.HasCheckConstraint("ck_event_hourly_durations_bucket", "bucket >= 1");
            table.HasCheckConstraint("ck_event_hourly_durations_event_count", "event_count >= 1");
        });

        builder.HasKey(count => new { count.SourceId, count.Hour, count.Bucket });
        builder.HasOne<Source>().WithMany().HasForeignKey(count => count.SourceId).OnDelete(DeleteBehavior.Restrict);
    }
}
