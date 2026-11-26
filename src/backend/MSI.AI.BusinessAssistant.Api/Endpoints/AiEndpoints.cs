using MSI.AI.BusinessAssistant.Application.Features.AiAgents;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Api.Endpoints;

/// <summary>AI assistant settings and usage (Phase 5). Settings contain owner instructions, so only admins see them.</summary>
public static class AiEndpoints
{
    public static void MapAiEndpoints(this RouteGroupBuilder api)
    {
        var ai = api.MapGroup("/orgs/{orgId:guid}/ai").RequireAuthorization().WithTags("AI");

        ai.MapGet("/agent", async (AiAgentHandlers h, CancellationToken ct) => (await h.GetAsync(ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);
        ai.MapPut("/agent", async (UpdateAiAgentRequest r, AiAgentHandlers h, CancellationToken ct) =>
                (await h.UpdateAsync(r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<UpdateAiAgentRequest>();
        ai.MapGet("/usage", async (AiAgentHandlers h, CancellationToken ct) => (await h.UsageAsync(ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);
        ai.MapPost("/test", async (AiTestRequest r, AiTestHandler h, CancellationToken ct) => (await h.RunAsync(r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<AiTestRequest>();
    }
}
