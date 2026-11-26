using Microsoft.Extensions.Options;
using MSI.AI.BusinessAssistant.Application.Features.Messaging;
using MSI.AI.BusinessAssistant.Domain.Organizations;
using MSI.AI.BusinessAssistant.Infrastructure.Meta;

namespace MSI.AI.BusinessAssistant.Api.Endpoints;

internal static class MessagingEndpoints
{
    /// <summary>
    /// Meta webhooks. Public, not cookie-authenticated and outside the CSRF group: authenticity comes from the
    /// X-Hub-Signature-256 HMAC over the raw body. Answers fast; processing happens in the job worker.
    /// </summary>
    public static void MapMetaWebhooks(this WebApplication app)
    {
        var hooks = app.MapGroup("/webhooks/meta").WithTags("Webhooks");

        hooks.MapGet("/", (HttpContext http, IOptions<MetaOptions> meta) =>
        {
            var q = http.Request.Query;
            var verifyToken = meta.Value.VerifyToken;
            return q["hub.mode"] == "subscribe" && verifyToken.Length > 0 && q["hub.verify_token"] == verifyToken
                ? Results.Text(q["hub.challenge"].ToString())
                : Results.StatusCode(StatusCodes.Status403Forbidden);
        });

        hooks.MapPost("/", async (HttpContext http, IOptions<MetaOptions> meta, MessengerWebhookIngest ingest, CancellationToken ct) =>
        {
            if (!meta.Value.IsConfigured)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            using var buffer = new MemoryStream();
            await http.Request.Body.CopyToAsync(buffer, ct);
            var raw = buffer.ToArray();
            if (!MetaSignature.IsValid(meta.Value.AppSecret, raw, http.Request.Headers["X-Hub-Signature-256"]))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            try
            {
                await ingest.IngestAsync(System.Text.Encoding.UTF8.GetString(raw), ct);
            }
            catch (System.Text.Json.JsonException)
            {
                return Results.BadRequest();
            }

            return Results.Ok();
        });
    }

    public static void MapMessagingEndpoints(this RouteGroupBuilder api)
    {
        var org = api.MapGroup("/orgs/{orgId:guid}").RequireAuthorization();

        var channels = org.MapGroup("/channels").WithTags("Channels");
        channels.MapGet("/", async (ChannelHandlers h, CancellationToken ct) => (await h.ListAsync(ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        channels.MapPost("/facebook/available-pages", async (FacebookTokenRequest r, ChannelHandlers h, CancellationToken ct) =>
                (await h.AvailablePagesAsync(r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<FacebookTokenRequest>();
        channels.MapPost("/facebook/connect", async (ConnectPagesRequest r, ChannelHandlers h, CancellationToken ct) =>
                (await h.ConnectAsync(r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<ConnectPagesRequest>();
        channels.MapDelete("/{channelId:guid}", async (Guid channelId, ChannelHandlers h, CancellationToken ct) =>
                (await h.DisconnectAsync(channelId, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);

        var inbox = org.MapGroup("/conversations").WithTags("Inbox");
        inbox.MapGet("/", async (string? status, bool? mine, DateTimeOffset? before, InboxHandlers h, CancellationToken ct) =>
                (await h.ListAsync(status, mine ?? false, before, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        inbox.MapGet("/unread-count", async (InboxHandlers h, CancellationToken ct) =>
            {
                var r = await h.UnreadCountAsync(ct);
                return r.IsSuccess ? Results.Ok(new { count = r.Value }) : r.ToProblem();
            })
            .RequireOrganizationRole(OrganizationRole.Viewer);
        inbox.MapGet("/{id:guid}", async (Guid id, InboxHandlers h, CancellationToken ct) => (await h.GetAsync(id, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        inbox.MapGet("/{id:guid}/messages", async (Guid id, DateTimeOffset? before, InboxHandlers h, CancellationToken ct) =>
                (await h.MessagesAsync(id, before, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        inbox.MapPost("/{id:guid}/messages", async (Guid id, ReplyRequest r, HttpContext http, InboxHandlers h, CancellationToken ct) =>
                (await h.ReplyAsync(id, r, http.Request.Headers["Idempotency-Key"], ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent).Validate<ReplyRequest>();
        inbox.MapPost("/{id:guid}/read", async (Guid id, InboxHandlers h, CancellationToken ct) => (await h.MarkReadAsync(id, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent);
        inbox.MapPost("/{id:guid}/assign", async (Guid id, AssignRequest r, InboxHandlers h, CancellationToken ct) =>
                (await h.AssignAsync(id, r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent);
        inbox.MapPost("/{id:guid}/close", async (Guid id, InboxHandlers h, CancellationToken ct) => (await h.SetOpenAsync(id, false, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent);
        inbox.MapPost("/{id:guid}/reopen", async (Guid id, InboxHandlers h, CancellationToken ct) => (await h.SetOpenAsync(id, true, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent);
        inbox.MapPost("/{id:guid}/takeover", async (Guid id, InboxHandlers h, CancellationToken ct) =>
                (await h.SetHandlingAsync(id, ai: false, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent);
        inbox.MapPost("/{id:guid}/return-to-ai", async (Guid id, InboxHandlers h, CancellationToken ct) =>
                (await h.SetHandlingAsync(id, ai: true, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent);

        var customers = org.MapGroup("/customers").WithTags("Inbox");
        customers.MapGet("/{id:guid}", async (Guid id, InboxHandlers h, CancellationToken ct) => (await h.GetCustomerAsync(id, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        customers.MapPut("/{id:guid}", async (Guid id, UpdateCustomerRequest r, InboxHandlers h, CancellationToken ct) =>
                (await h.UpdateCustomerAsync(id, r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent).Validate<UpdateCustomerRequest>();
    }
}
