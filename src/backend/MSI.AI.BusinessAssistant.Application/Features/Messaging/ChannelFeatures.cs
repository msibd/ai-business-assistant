using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Domain.Messaging;

namespace MSI.AI.BusinessAssistant.Application.Features.Messaging;

public sealed record FacebookTokenRequest(string UserAccessToken);

public sealed record ConnectPagesRequest(string UserAccessToken, IReadOnlyList<string> PageIds);

public sealed record AvailablePageDto(string Id, string Name, bool CanMessage, string State);

public sealed record ChannelDto(Guid Id, string Provider, string ExternalId, string Name, string Status, DateTimeOffset ConnectedAt);

public sealed class FacebookTokenRequestValidator : AbstractValidator<FacebookTokenRequest>
{
    public FacebookTokenRequestValidator() => RuleFor(x => x.UserAccessToken).NotEmpty().MaximumLength(2000);
}

public sealed class ConnectPagesRequestValidator : AbstractValidator<ConnectPagesRequest>
{
    public ConnectPagesRequestValidator()
    {
        RuleFor(x => x.UserAccessToken).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.PageIds).NotEmpty().Must(p => p.Count <= 20).WithMessage("Choose 1 to 20 Pages.");
        RuleForEach(x => x.PageIds).NotEmpty().MaximumLength(64).Matches("^[0-9]+$");
    }
}

internal static class ChannelErrors
{
    public static readonly Error NotConfigured =
        Error.Conflict("meta_not_configured", "Facebook connection is not set up on this server yet.");

    public static readonly Error FacebookRejected = Error.Conflict("facebook_rejected",
        "Facebook did not accept the request. Log in to Facebook again and allow all requested permissions.");

    public static readonly Error PageNotFound =
        Error.Validation("page_not_found", "That Page is not in your Facebook account or you cannot manage it.", "pageIds");

    public static Error ConnectedElsewhere(string name) =>
        Error.Conflict("page_connected_elsewhere", $"The Page \"{name}\" is already connected to another business.", "pageIds");
}

/// <summary>
/// Connecting Facebook Pages. The browser does Facebook Login and sends the short-lived user token once;
/// the server exchanges it, reads the Page tokens, stores them encrypted and subscribes the app to the Page.
/// The user token is never stored. A Page can be active in only one business (otherwise messages could be
/// routed to the wrong tenant), which is why "connected elsewhere" needs a cross-tenant check.
/// </summary>
public sealed class ChannelHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    IMessengerClient messenger,
    ITokenProtector tokens,
    AuditTrail audit,
    TimeProvider clock)
{
    public async Task<Result<IReadOnlyList<ChannelDto>>> ListAsync(CancellationToken ct) =>
        await db.ChannelConnections
            .Where(c => c.Status != ChannelStatus.Disconnected)
            .OrderBy(c => c.DisplayName)
            .Select(c => new ChannelDto(c.Id, "facebook_page", c.ExternalId, c.DisplayName,
                c.Status == ChannelStatus.Active ? "active" : "token_invalid", c.CreatedAt))
            .ToListAsync(ct);

    public async Task<Result<IReadOnlyList<AvailablePageDto>>> AvailablePagesAsync(FacebookTokenRequest r, CancellationToken ct)
    {
        if (!messenger.IsConfigured)
        {
            return ChannelErrors.NotConfigured;
        }

        IReadOnlyList<FacebookPageInfo> pages;
        try
        {
            var userToken = await messenger.ExchangeUserTokenAsync(r.UserAccessToken, ct);
            pages = await messenger.GetPagesAsync(userToken, ct);
        }
        catch (HttpRequestException)
        {
            return ChannelErrors.FacebookRejected;
        }

        var ids = pages.Select(p => p.Id).ToList();
        var active = await ActiveConnectionsAsync(ids, ct);

        return pages.Select(p => new AvailablePageDto(p.Id, p.Name, CanMessage(p),
            !active.TryGetValue(p.Id, out var orgId) ? "available"
            : orgId == tenant.OrganizationId ? "connected_here" : "connected_elsewhere")).ToList();
    }

    public async Task<Result<IReadOnlyList<ChannelDto>>> ConnectAsync(ConnectPagesRequest r, CancellationToken ct)
    {
        if (!messenger.IsConfigured || !tokens.IsConfigured)
        {
            return ChannelErrors.NotConfigured;
        }

        Dictionary<string, FacebookPageInfo> pages;
        try
        {
            var userToken = await messenger.ExchangeUserTokenAsync(r.UserAccessToken, ct);
            pages = (await messenger.GetPagesAsync(userToken, ct)).ToDictionary(p => p.Id);
        }
        catch (HttpRequestException)
        {
            return ChannelErrors.FacebookRejected;
        }
        var active = await ActiveConnectionsAsync([.. r.PageIds], ct);
        foreach (var id in r.PageIds.Distinct())
        {
            if (!pages.TryGetValue(id, out var page) || !CanMessage(page))
            {
                return ChannelErrors.PageNotFound;
            }

            if (active.TryGetValue(id, out var orgId) && orgId != tenant.OrganizationId)
            {
                return ChannelErrors.ConnectedElsewhere(page.Name);
            }
        }

        var now = clock.GetUtcNow();
        var orgChannels = await db.ChannelConnections.Where(c => r.PageIds.Contains(c.ExternalId)).ToListAsync(ct);
        foreach (var id in r.PageIds.Distinct())
        {
            var page = pages[id];
            try
            {
                await messenger.SubscribeAppAsync(page.Id, page.AccessToken, ct);
            }
            catch (HttpRequestException)
            {
                return ChannelErrors.FacebookRejected;
            }

            var (cipher, version) = tokens.Protect(page.AccessToken);
            var existing = orgChannels.FirstOrDefault(c => c.ExternalId == id);
            if (existing is null)
            {
                var channel = ChannelConnection.ConnectFacebookPage(tenant.OrganizationId!.Value, page.Id, page.Name, cipher,
                    version, currentUser.UserId!.Value, now);
                db.ChannelConnections.Add(channel);
                audit.Record("channel.connected", channel.OrganizationId, "channel", channel.Id, new { page.Id, page.Name });
            }
            else
            {
                existing.Reconnect(page.Name, cipher, version, currentUser.UserId!.Value, now);
                audit.Record("channel.reconnected", existing.OrganizationId, "channel", existing.Id, new { page.Id, page.Name });
            }
        }

        await db.SaveChangesAsync(ct);
        return (await ListAsync(ct)).Value.ToList();
    }

    public async Task<Result> DisconnectAsync(Guid channelId, CancellationToken ct)
    {
        var channel = await db.ChannelConnections.SingleOrDefaultAsync(c => c.Id == channelId, ct);
        if (channel is null || channel.Status == ChannelStatus.Disconnected)
        {
            return Error.NotFound();
        }

        if (channel.IsActive && messenger.IsConfigured && tokens.IsConfigured)
        {
            try
            {
                var token = tokens.Unprotect(channel.AccessTokenCiphertext, channel.TokenKeyVersion);
                await messenger.UnsubscribeAppAsync(channel.ExternalId, token, ct);
            }
            catch (HttpRequestException)
            {
                // Best effort: the token is wiped below either way, so we can no longer act for the Page.
            }
        }

        channel.Disconnect(clock.GetUtcNow());
        audit.Record("channel.disconnected", channel.OrganizationId, "channel", channel.Id, new { channel.ExternalId });
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>Page id → organization for active connections anywhere (tenant filter bypassed on purpose).</summary>
    private async Task<Dictionary<string, Guid>> ActiveConnectionsAsync(List<string> pageIds, CancellationToken ct) =>
        await db.ChannelConnections
            .IgnoreQueryFilters([QueryFilterNames.Tenant])
            .Where(c => c.Provider == ChannelProvider.FacebookPage && pageIds.Contains(c.ExternalId) && c.Status != ChannelStatus.Disconnected)
            .ToDictionaryAsync(c => c.ExternalId, c => c.OrganizationId, ct);

    /// <summary>Sending and subscribing need the MODERATE (or MANAGE) task on the Page.</summary>
    private static bool CanMessage(FacebookPageInfo page) =>
        page.Tasks.Count == 0 || page.Tasks.Contains("MODERATE") || page.Tasks.Contains("MANAGE");
}
