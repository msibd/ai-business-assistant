using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MSI.AI.BusinessAssistant.Domain.Auditing;
using MSI.AI.BusinessAssistant.Domain.Organizations;
using MSI.AI.BusinessAssistant.Infrastructure.Identity;

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence.Configurations;

internal static class EnumText
{
    /// <summary>Stores enums as lowercase snake_case text (matches the CHECK constraints).</summary>
    public static PropertyBuilder<TEnum> AsSnakeText<TEnum>(this PropertyBuilder<TEnum> property)
        where TEnum : struct, Enum =>
        property.HasConversion(v => ToSnake(v.ToString()), v => Enum.Parse<TEnum>(v.Replace("_", ""), true))
            .HasMaxLength(50);

    public static string ToSnake(string name) =>
        string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

    public static string CheckIn<TEnum>(string column) where TEnum : struct, Enum =>
        $"{column} IN ({string.Join(", ", Enum.GetNames<TEnum>().Select(n => $"'{ToSnake(n)}'"))})";
}

internal sealed class ApplicationUserConfig : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> e)
    {
        e.ToTable("users", t =>
        {
            t.HasCheckConstraint("ck_users_full_name_len", "char_length(full_name) <= 200");
            t.HasCheckConstraint("ck_users_locale", "locale IN ('bn', 'en')");
        });
        e.Property(x => x.FullName).IsRequired().HasMaxLength(200);
        e.Property(x => x.Locale).IsRequired().HasMaxLength(5);
        // Identity's default EmailIndex is not unique; enforce uniqueness in the database too (race-safe).
        e.HasIndex(x => x.NormalizedEmail).HasDatabaseName("ux_users_normalized_email").IsUnique();
        e.HasIndex(x => x.NormalizedUserName).HasDatabaseName("ux_users_normalized_user_name").IsUnique();
    }
}

internal sealed class IdentityTablesConfig :
    IEntityTypeConfiguration<IdentityUserClaim<Guid>>,
    IEntityTypeConfiguration<IdentityUserLogin<Guid>>,
    IEntityTypeConfiguration<IdentityUserToken<Guid>>
{
    public void Configure(EntityTypeBuilder<IdentityUserClaim<Guid>> e) => e.ToTable("user_claims");

    public void Configure(EntityTypeBuilder<IdentityUserLogin<Guid>> e) => e.ToTable("user_logins");

    public void Configure(EntityTypeBuilder<IdentityUserToken<Guid>> e) => e.ToTable("user_tokens");
}

internal sealed class OrganizationConfig : IEntityTypeConfiguration<Organization>
{
    public void Configure(EntityTypeBuilder<Organization> e)
    {
        e.ToTable("organizations", t =>
        {
            t.HasCheckConstraint("ck_organizations_slug", "slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$' AND char_length(slug) BETWEEN 3 AND 50");
            t.HasCheckConstraint("ck_organizations_industry", EnumText.CheckIn<Industry>("industry"));
            t.HasCheckConstraint("ck_organizations_status", EnumText.CheckIn<OrganizationStatus>("status"));
            t.HasCheckConstraint("ck_organizations_retention", "message_retention_days BETWEEN 30 AND 3650");
            t.HasCheckConstraint("ck_organizations_locale", "locale IN ('bn', 'en')");
            t.HasCheckConstraint("ck_organizations_verification_status", EnumText.CheckIn<VerificationStatus>("verification_status"));
        });
        e.Property(x => x.VerificationStatus).AsSnakeText().HasDefaultValue(VerificationStatus.Unverified)
            .HasSentinel((VerificationStatus)(-1)); // the enum's zero value is a real value; always insert it
        e.HasKey(x => x.Id);
        e.Property(x => x.Name).IsRequired().HasMaxLength(Organization.NameMaxLength);
        e.Property(x => x.Slug).IsRequired().HasMaxLength(Organization.SlugMaxLength);
        e.HasIndex(x => x.Slug).IsUnique();
        e.Property(x => x.Industry).AsSnakeText();
        e.Property(x => x.Status).AsSnakeText();
        e.Property(x => x.Timezone).IsRequired().HasMaxLength(64);
        e.Property(x => x.Currency).IsRequired().HasMaxLength(3).IsFixedLength();
        e.Property(x => x.Locale).IsRequired().HasMaxLength(5);
        e.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class OrganizationMemberConfig : IEntityTypeConfiguration<OrganizationMember>
{
    public void Configure(EntityTypeBuilder<OrganizationMember> e)
    {
        e.ToTable("organization_members", t =>
        {
            t.HasCheckConstraint("ck_members_role", EnumText.CheckIn<OrganizationRole>("role"));
            t.HasCheckConstraint("ck_members_status", EnumText.CheckIn<MemberStatus>("status"));
        });
        e.HasKey(x => x.Id);
        // (organization_id, id) lets tenant-owned children use composite tenant FKs (DATABASE.md §3).
        e.HasAlternateKey(x => new { x.OrganizationId, x.Id });
        e.Property(x => x.Role).AsSnakeText();
        e.Property(x => x.Status).AsSnakeText();
        e.HasIndex(x => new { x.OrganizationId, x.UserId }).IsUnique();
        e.HasIndex(x => x.UserId);
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        e.Property<uint>("xmin").IsRowVersion();
    }
}

internal sealed class InvitationConfig : IEntityTypeConfiguration<Invitation>
{
    public void Configure(EntityTypeBuilder<Invitation> e)
    {
        e.ToTable("invitations", t =>
        {
            t.HasCheckConstraint("ck_invitations_role", "role IN ('admin', 'agent', 'viewer')");
            t.HasCheckConstraint("ck_invitations_token_hash_len", "octet_length(token_hash) = 32");
        });
        e.HasKey(x => x.Id);
        e.Property(x => x.Role).AsSnakeText();
        e.Property(x => x.NormalizedEmail).IsRequired().HasMaxLength(256);
        e.Property(x => x.TokenHash).IsRequired();
        e.HasIndex(x => x.TokenHash).IsUnique();
        // At most one open invitation per email per organization.
        e.HasIndex(x => new { x.OrganizationId, x.NormalizedEmail }).IsUnique()
            .HasFilter("accepted_at IS NULL AND revoked_at IS NULL");
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.InvitedByUserId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class AuditLogConfig : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> e)
    {
        e.ToTable("audit_logs", t => t.HasCheckConstraint("ck_audit_actor_type", EnumText.CheckIn<AuditActorType>("actor_type")));
        e.HasKey(x => x.Id);
        e.Property(x => x.ActorType).AsSnakeText();
        e.Property(x => x.Action).IsRequired().HasMaxLength(100);
        e.Property(x => x.EntityType).HasMaxLength(100);
        e.Property(x => x.IpAddress).HasMaxLength(45);
        e.Property(x => x.UserAgent).HasMaxLength(500);
        e.Property(x => x.CorrelationId).HasMaxLength(100);
        e.Property(x => x.Data).HasColumnType("jsonb");
        // No foreign keys on purpose: evidence must survive deletion of the actor or tenant.
        e.HasIndex(x => new { x.OrganizationId, x.CreatedAt }).IsDescending(false, true);
        e.HasIndex(x => x.CreatedAt).HasMethod("brin");
    }
}
