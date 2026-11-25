using MSI.AI.BusinessAssistant.Domain.Common;

namespace MSI.AI.BusinessAssistant.Domain.Auditing;

public enum AuditActorType
{
    User,
    PlatformAdmin,
    System,
    Ai,
    Webhook,
}

/// <summary>
/// Append-only record of a security-relevant action. Not tenant-filtered (organization may be null for
/// platform events) and has no foreign keys, so evidence survives deletion of the actor or tenant.
/// Never put secrets, passwords or tokens in <see cref="Data"/>.
/// </summary>
public sealed class AuditLog : Entity
{
    private AuditLog()
    {
    }

    public Guid? OrganizationId { get; private set; }
    public AuditActorType ActorType { get; private set; }
    public Guid? ActorUserId { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string? EntityType { get; private set; }
    public Guid? EntityId { get; private set; }
    public string? IpAddress { get; private set; }
    public string? UserAgent { get; private set; }
    public string? Data { get; private set; }
    public string? CorrelationId { get; private set; }

    public static AuditLog Record(
        string action,
        AuditActorType actorType,
        Guid? actorUserId,
        Guid? organizationId,
        string? entityType,
        Guid? entityId,
        string? ipAddress,
        string? userAgent,
        string? correlationId,
        string? dataJson,
        DateTimeOffset now) =>
        new()
        {
            Action = action,
            ActorType = actorType,
            ActorUserId = actorUserId,
            OrganizationId = organizationId,
            EntityType = entityType,
            EntityId = entityId,
            IpAddress = ipAddress,
            UserAgent = userAgent is { Length: > 500 } ? userAgent[..500] : userAgent,
            CorrelationId = correlationId,
            Data = dataJson,
            CreatedAt = now,
        };
}
