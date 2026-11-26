using MSI.AI.BusinessAssistant.Domain.Common;

namespace MSI.AI.BusinessAssistant.Domain.Organizations;

public enum Industry
{
    Healthcare,
    Commerce,
    Hotel,
    Salon,
}

public enum OrganizationStatus
{
    Active,
    Suspended,
    PendingDeletion,
}

/// <summary>
/// Platform check that the business is real (ROADMAP "Client verification"). Until verified, a business can set up
/// and test, but cannot connect a Facebook Page or get live AI replies (enforcement arrives with the review flow).
/// </summary>
public enum VerificationStatus
{
    Unverified,
    Submitted,
    Verified,
    Rejected,
}

/// <summary>A business using the platform. Its Id is the tenant id.</summary>
public sealed class Organization : Entity
{
    public const int NameMaxLength = 200;
    public const int SlugMinLength = 3;
    public const int SlugMaxLength = 50;

    private Organization()
    {
    }

    public string Name { get; private set; } = string.Empty;
    public string Slug { get; private set; } = string.Empty;
    public Industry Industry { get; private set; }
    public string Timezone { get; private set; } = "Asia/Dhaka";
    public string Currency { get; private set; } = "BDT";
    public string Locale { get; private set; } = "bn";
    public OrganizationStatus Status { get; private set; } = OrganizationStatus.Active;
    public int MessageRetentionDays { get; private set; } = 365;
    public VerificationStatus VerificationStatus { get; private set; } = VerificationStatus.Unverified;
    public DateTimeOffset? VerifiedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static Organization Create(string name, string slug, Industry industry, string timezone, string locale,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > NameMaxLength)
        {
            throw new DomainException("Organization name is required and must be at most 200 characters.");
        }

        if (!IsValidSlug(slug))
        {
            throw new DomainException("Organization slug is invalid.");
        }

        return new Organization
        {
            Name = name.Trim(),
            Slug = slug,
            Industry = industry,
            Timezone = timezone,
            Locale = locale,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public void UpdateProfile(string name, string timezone, string locale, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > NameMaxLength)
        {
            throw new DomainException("Organization name is required and must be at most 200 characters.");
        }

        Name = name.Trim();
        Timezone = timezone;
        Locale = locale;
        UpdatedAt = now;
    }

    public bool IsActive => Status == OrganizationStatus.Active;

    /// <summary>Lowercase ASCII letters, digits and single hyphens; 3–50 characters.</summary>
    public static bool IsValidSlug(string? slug)
    {
        if (slug is null || slug.Length < SlugMinLength || slug.Length > SlugMaxLength)
        {
            return false;
        }

        if (slug[0] == '-' || slug[^1] == '-' || slug.Contains("--", StringComparison.Ordinal))
        {
            return false;
        }

        return slug.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
    }
}
