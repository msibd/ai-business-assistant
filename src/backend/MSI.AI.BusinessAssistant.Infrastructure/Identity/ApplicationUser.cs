using Microsoft.AspNetCore.Identity;

namespace MSI.AI.BusinessAssistant.Infrastructure.Identity;

/// <summary>ASP.NET Core Identity user. Tenant roles are NOT here; they live on organization memberships.</summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public ApplicationUser()
    {
        Id = Guid.CreateVersion7();
        SecurityStamp = Guid.NewGuid().ToString();
    }

    public string FullName { get; set; } = string.Empty;

    public string Locale { get; set; } = "bn";

    /// <summary>Platform super admin (separate from tenant roles). Not settable through any public endpoint.</summary>
    public bool IsPlatformAdmin { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastLoginAt { get; set; }
}
