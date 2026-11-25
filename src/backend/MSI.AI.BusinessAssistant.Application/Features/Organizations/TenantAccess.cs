using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Application.Features.Organizations;

/// <summary>
/// Verifies that the current user is an active member of the organization with at least the required role,
/// then sets <see cref="ITenantContext"/>. Every <c>/orgs/{orgId}/...</c> endpoint goes through this.
/// Non-members get 404 (the organization's existence is not revealed); members with a lower role get 403.
/// </summary>
public sealed class TenantAccess(IAppDbContext db, ICurrentUser currentUser, ITenantContext tenant)
{
    public async Task<Result> EnterAsync(Guid organizationId, OrganizationRole requiredRole, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Error.Unauthorized("not_authenticated", "Please sign in.");
        }

        var access = await db.OrganizationMembers
            .IgnoreQueryFilters([QueryFilterNames.Tenant])
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId && m.Status == MemberStatus.Active)
            .Join(db.Organizations, m => m.OrganizationId, o => o.Id, (m, o) => new { m.Role, o.Status })
            .SingleOrDefaultAsync(ct);

        if (access is null)
        {
            return Error.NotFound();
        }

        if (access.Status != OrganizationStatus.Active)
        {
            return Error.Forbidden("organization_suspended", "This organization is not active.");
        }

        if (access.Role < requiredRole)
        {
            return Error.Forbidden();
        }

        tenant.Set(organizationId, access.Role);
        return Result.Success();
    }
}
