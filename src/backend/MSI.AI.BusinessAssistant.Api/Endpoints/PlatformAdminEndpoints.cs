using MSI.AI.BusinessAssistant.Application.Features.Platform;

namespace MSI.AI.BusinessAssistant.Api.Endpoints;

/// <summary>Platform super admin area (read-only for now; verification decisions come with the review flow).</summary>
public static class PlatformAdminEndpoints
{
    public static void MapPlatformAdminEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin").RequireAuthorization().RequirePlatformAdmin().WithTags("Platform admin");

        admin.MapGet("/stats", async (PlatformAdminHandlers h, CancellationToken ct) => (await h.StatsAsync(ct)).OkOrProblem());
        admin.MapGet("/organizations", async (string? search, string? verification, PlatformAdminHandlers h, CancellationToken ct) =>
            (await h.OrganizationsAsync(search, verification, ct)).OkOrProblem());
        admin.MapGet("/organizations/{id:guid}", async (Guid id, PlatformAdminHandlers h, CancellationToken ct) =>
            (await h.OrganizationAsync(id, ct)).OkOrProblem());
        admin.MapGet("/clients", async (string? search, PlatformAdminHandlers h, CancellationToken ct) =>
            (await h.ClientsAsync(search, ct)).OkOrProblem());
    }
}
