using MSI.AI.BusinessAssistant.Domain.Common;

namespace MSI.AI.BusinessAssistant.Domain.Organizations;

/// <summary>
/// An invitation to join an organization. Only the SHA-256 hash of the token is stored; the raw token
/// exists only in the invitation email, so a database leak cannot be used to join organizations.
/// </summary>
public sealed class Invitation : Entity, ITenantOwned
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private Invitation()
    {
    }

    public Guid OrganizationId { get; private set; }
    public string NormalizedEmail { get; private set; } = string.Empty;
    public OrganizationRole Role { get; private set; }
    public byte[] TokenHash { get; private set; } = [];
    public Guid? InvitedByUserId { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? AcceptedAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    public static Invitation Create(Guid organizationId, string normalizedEmail, OrganizationRole role, byte[] tokenHash,
        Guid invitedByUserId, DateTimeOffset now)
    {
        if (role == OrganizationRole.Owner)
        {
            throw new DomainException("Owners are not invited; ownership is transferred.");
        }

        return new Invitation
        {
            OrganizationId = organizationId,
            NormalizedEmail = normalizedEmail,
            Role = role,
            TokenHash = tokenHash,
            InvitedByUserId = invitedByUserId,
            CreatedAt = now,
            ExpiresAt = now + Lifetime,
        };
    }

    public bool IsPending(DateTimeOffset now) => AcceptedAt is null && RevokedAt is null && ExpiresAt > now;

    public void Accept(DateTimeOffset now)
    {
        if (!IsPending(now))
        {
            throw new DomainException("Only a pending invitation can be accepted.");
        }

        AcceptedAt = now;
    }

    public void Revoke(DateTimeOffset now)
    {
        if (AcceptedAt is null && RevokedAt is null)
        {
            RevokedAt = now;
        }
    }
}
