using MSI.AI.BusinessAssistant.Domain.Common;

namespace MSI.AI.BusinessAssistant.Domain.Organizations;

/// <summary>Tenant roles, ordered from least to most privileged.</summary>
public enum OrganizationRole
{
    Viewer = 0,
    Agent = 1,
    Admin = 2,
    Owner = 3,
}

public enum MemberStatus
{
    Active,
    Disabled,
}

/// <summary>A user's membership in an organization, carrying the tenant role.</summary>
public sealed class OrganizationMember : Entity, ITenantOwned
{
    private OrganizationMember()
    {
    }

    public Guid OrganizationId { get; private set; }
    public Guid UserId { get; private set; }
    public OrganizationRole Role { get; private set; }
    public MemberStatus Status { get; private set; } = MemberStatus.Active;
    public DateTimeOffset UpdatedAt { get; private set; }

    public static OrganizationMember Create(Guid organizationId, Guid userId, OrganizationRole role, DateTimeOffset now) =>
        new()
        {
            OrganizationId = organizationId,
            UserId = userId,
            Role = role,
            CreatedAt = now,
            UpdatedAt = now,
        };

    public bool IsActive => Status == MemberStatus.Active;

    public bool HasAtLeast(OrganizationRole required) => IsActive && Role >= required;

    /// <summary>Changes a non-owner role. Ownership only moves through <see cref="TransferOwnership"/>.</summary>
    public void ChangeRole(OrganizationRole newRole, DateTimeOffset now)
    {
        if (Role == OrganizationRole.Owner || newRole == OrganizationRole.Owner)
        {
            throw new DomainException("Ownership can only be transferred, not assigned.");
        }

        Role = newRole;
        UpdatedAt = now;
    }

    /// <summary>Moves ownership from <paramref name="currentOwner"/> to <paramref name="newOwner"/> (who becomes Owner; the old owner becomes Admin).</summary>
    public static void TransferOwnership(OrganizationMember currentOwner, OrganizationMember newOwner, DateTimeOffset now)
    {
        if (currentOwner.Role != OrganizationRole.Owner)
        {
            throw new DomainException("Only the owner can transfer ownership.");
        }

        if (currentOwner.OrganizationId != newOwner.OrganizationId || currentOwner.Id == newOwner.Id || !newOwner.IsActive)
        {
            throw new DomainException("Ownership must go to another active member of the same organization.");
        }

        newOwner.Role = OrganizationRole.Owner;
        newOwner.UpdatedAt = now;
        currentOwner.Role = OrganizationRole.Admin;
        currentOwner.UpdatedAt = now;
    }
}
