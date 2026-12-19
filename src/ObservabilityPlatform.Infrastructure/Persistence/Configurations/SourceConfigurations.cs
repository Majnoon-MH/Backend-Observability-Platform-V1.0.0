using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ObservabilityPlatform.Domain.Sources;

namespace ObservabilityPlatform.Infrastructure.Persistence.Configurations;

internal sealed class SourceConfiguration : IEntityTypeConfiguration<Source>
{
    /// <summary>Shadow column <c>lower(name)</c> with a unique index: names are unique, ignoring case.</summary>
    public const string NameKey = "NameKey";

    public void Configure(EntityTypeBuilder<Source> builder)
    {
        builder.ToTable("sources", table =>
            table.HasCheckConstraint("ck_sources_status", ModelConversions.EnumCheck<SourceStatus>("status")));

        builder.HasKey(source => source.Id);
        builder.Property(source => source.Id).ValueGeneratedNever();
        builder.Property(source => source.Name).HasMaxLength(Source.NameMaxLength).IsRequired();
        builder.Property<string>(NameKey).HasMaxLength(Source.NameMaxLength).HasComputedColumnSql("lower(name)", stored: true).IsRequired();
        builder.HasIndex(NameKey).IsUnique();
        builder.Property(source => source.Description).HasMaxLength(Source.DescriptionMaxLength);
        builder.Property(source => source.Status).HasConversion<short>();

        builder.HasMany(source => source.Keys).WithOne().HasForeignKey(key => key.SourceId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(source => source.Keys).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class SourceApiKeyConfiguration : IEntityTypeConfiguration<SourceApiKey>
{
    /// <summary>The field that holds the SHA-256 of the secret; the class exposes no property for it.</summary>
    public const string SecretHashField = "_secretHash";

    public void Configure(EntityTypeBuilder<SourceApiKey> builder)
    {
        builder.ToTable("source_api_keys", table =>
        {
            table.HasCheckConstraint("ck_source_api_keys_secret_hash_length", $"octet_length(secret_hash) = {SourceApiKey.SecretHashLength}");
            table.HasCheckConstraint("ck_source_api_keys_revocation", "(revoked_at IS NULL) = (revoked_by_user_id IS NULL)");
        });

        builder.HasKey(key => key.Id);
        builder.Property(key => key.Id).ValueGeneratedNever();
        builder.Property(key => key.KeyId).HasMaxLength(SourceApiKey.KeyIdMaxLength).IsRequired();
        builder.HasIndex(key => key.KeyId).IsUnique();
        builder.Property<byte[]>(SecretHashField).HasColumnName("secret_hash").IsRequired();
        builder.Property(key => key.Label).HasMaxLength(SourceApiKey.LabelMaxLength);
    }
}
