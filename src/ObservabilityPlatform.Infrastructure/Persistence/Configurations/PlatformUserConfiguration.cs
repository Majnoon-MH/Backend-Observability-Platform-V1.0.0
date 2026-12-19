using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Domain.Sources;

namespace ObservabilityPlatform.Infrastructure.Persistence.Configurations;

internal sealed class PlatformUserConfiguration : IEntityTypeConfiguration<PlatformUser>
{
    /// <summary>The shadow foreign key of <c>user_roles</c> and <c>user_source_access</c>.</summary>
    public const string UserId = "UserId";

    public void Configure(EntityTypeBuilder<PlatformUser> builder)
    {
        builder.ToTable("platform_users", table =>
            table.HasCheckConstraint("ck_platform_users_status", ModelConversions.EnumCheck<UserStatus>("status")));

        builder.HasKey(user => user.Id);
        builder.Property(user => user.Id).ValueGeneratedNever();
        builder.Property(user => user.Issuer).HasMaxLength(PlatformUser.IssuerMaxLength).IsRequired();
        builder.Property(user => user.Subject).HasMaxLength(PlatformUser.SubjectMaxLength).IsRequired();
        builder.HasIndex(user => new { user.Issuer, user.Subject }).IsUnique();
        builder.Property(user => user.Email).HasMaxLength(PlatformUser.EmailMaxLength);
        builder.Property(user => user.DisplayName).HasMaxLength(PlatformUser.DisplayNameMaxLength).IsRequired();
        builder.Property(user => user.Status).HasConversion<short>();

        builder.OwnsMany(user => user.RoleAssignments, roles =>
        {
            roles.ToTable("user_roles", table => table.HasCheckConstraint("ck_user_roles_role", ModelConversions.EnumCheck<Role>("role")));
            roles.WithOwner().HasForeignKey(UserId);
            roles.Property(assignment => assignment.Role).HasConversion<short>();
            roles.HasKey(UserId, nameof(RoleAssignment.Role));
        });
        builder.Navigation(user => user.RoleAssignments).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.OwnsMany(user => user.SourceAccessGrants, grants =>
        {
            grants.ToTable("user_source_access");
            grants.WithOwner().HasForeignKey(UserId);
            grants.HasKey(UserId, nameof(SourceAccessGrant.SourceId));
            grants.HasOne<Source>().WithMany().HasForeignKey(grant => grant.SourceId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Navigation(user => user.SourceAccessGrants).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
