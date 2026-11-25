namespace MSI.AI.BusinessAssistant.Application.Common;

public static class QueryFilterNames
{
    /// <summary>
    /// EF Core named query filter that restricts tenant-owned rows to <c>ITenantContext.OrganizationId</c>.
    /// Bypassing it is allowed only where rows are restricted by the current user id instead
    /// (membership resolution, /me), by a secret token hash (accepting an invitation),
    /// or in audited platform-admin features.
    /// </summary>
    public const string Tenant = "Tenant";
}
