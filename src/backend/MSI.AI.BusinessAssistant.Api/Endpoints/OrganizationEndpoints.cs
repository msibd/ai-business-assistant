using MSI.AI.BusinessAssistant.Application.Features.Organizations;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Api.Endpoints;

internal static class OrganizationEndpoints
{
    public static void MapOrganizationEndpoints(this RouteGroupBuilder api)
    {
        var orgs = api.MapGroup("/orgs").WithTags("Organizations").RequireAuthorization();

        orgs.MapPost("/", async (CreateOrganizationRequest request, CreateOrganizationHandler handler, CancellationToken ct) =>
            {
                var result = await handler.HandleAsync(request, ct);
                return result.IsSuccess
                    ? TypedResults.Created($"/api/v1/orgs/{result.Value.Id}", result.Value)
                    : result.ToProblem();
            })
            .Validate<CreateOrganizationRequest>();

        var org = orgs.MapGroup("/{orgId:guid}");

        org.MapGet("/", async (GetOrganizationHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);

        org.MapPatch("/", async (UpdateOrganizationRequest request, UpdateOrganizationHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin)
            .Validate<UpdateOrganizationRequest>();

        org.MapPost("/transfer-ownership", async (TransferOwnershipRequest request, TransferOwnershipHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Owner)
            .Validate<TransferOwnershipRequest>();

        // Members
        org.MapGet("/members", async (ListMembersHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);

        org.MapPatch("/members/{memberId:guid}", async (Guid memberId, ChangeMemberRoleRequest request, ChangeMemberRoleHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(memberId, request, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Owner)
            .Validate<ChangeMemberRoleRequest>();

        // Viewer minimum so anyone can leave; the handler applies the finer removal rules.
        org.MapDelete("/members/{memberId:guid}", async (Guid memberId, RemoveMemberHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(memberId, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);

        // Invitations
        org.MapGet("/invitations", async (ListInvitationsHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);

        org.MapPost("/invitations", async (CreateInvitationRequest request, CreateInvitationHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin)
            .Validate<CreateInvitationRequest>();

        org.MapDelete("/invitations/{invitationId:guid}", async (Guid invitationId, RevokeInvitationHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(invitationId, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);

        // Accepting is not tenant-scoped yet (the caller is not a member until it succeeds).
        api.MapPost("/invitations/accept", async (AcceptInvitationRequest request, AcceptInvitationHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).OkOrProblem())
            .RequireAuthorization()
            .RequireRateLimiting(AuthEndpoints.RateLimitPolicy)
            .Validate<AcceptInvitationRequest>()
            .WithTags("Organizations");
    }
}
