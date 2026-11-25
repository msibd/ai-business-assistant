namespace MSI.AI.BusinessAssistant.Domain.Common;

/// <summary>Base for entities with a time-ordered UUIDv7 key.</summary>
public abstract class Entity
{
    public Guid Id { get; protected init; } = Guid.CreateVersion7();

    public DateTimeOffset CreatedAt { get; protected init; }
}

/// <summary>Marks an entity that belongs to exactly one organization (tenant).</summary>
public interface ITenantOwned
{
    Guid OrganizationId { get; }
}

/// <summary>Thrown when a domain rule is violated by code (not by user input, which is validated earlier).</summary>
public sealed class DomainException(string message) : Exception(message);
