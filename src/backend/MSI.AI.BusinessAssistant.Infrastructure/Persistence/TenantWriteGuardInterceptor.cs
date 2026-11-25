using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.Common;

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence;

/// <summary>
/// Last application-level check before data is written: every added, modified or deleted tenant-owned
/// row must belong to the current tenant. Reads are protected by the query filter; this protects writes.
/// </summary>
internal sealed class TenantWriteGuardInterceptor(ITenantContext tenant) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Check(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Check(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Check(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (tenant.OrganizationId is not { } current || entry.Entity.OrganizationId != current)
            {
                throw new InvalidOperationException(
                    $"Tenant write guard: {entry.Metadata.ClrType.Name} does not belong to the current tenant.");
            }
        }
    }
}
