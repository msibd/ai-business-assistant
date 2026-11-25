using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Infrastructure.Tenancy;

/// <summary>Scoped (one per request/job). Can be set once; switching to another tenant in the same scope is a bug.</summary>
internal sealed class TenantContext : ITenantContext
{
    public Guid? OrganizationId { get; private set; }

    public OrganizationRole? Role { get; private set; }

    public void Set(Guid organizationId, OrganizationRole role)
    {
        if (OrganizationId is { } current && current != organizationId)
        {
            throw new InvalidOperationException("The tenant of this scope is already set to another organization.");
        }

        OrganizationId = organizationId;
        Role = role;
    }
}
