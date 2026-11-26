using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Features.Organizations;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Api.Realtime;

/// <summary>
/// Realtime inbox updates. Clients join an organization group only after the same membership check as the
/// REST API; they never send data through the hub (all writes go through REST).
/// </summary>
[Authorize]
internal sealed class InboxHub(TenantAccess access) : Hub
{
    public const string Path = "/hubs/inbox";

    public static string Group(Guid organizationId) => $"org:{organizationId}";

    public async Task<bool> JoinOrganization(Guid organizationId)
    {
        var result = await access.EnterAsync(organizationId, OrganizationRole.Viewer, Context.ConnectionAborted);
        if (!result.IsSuccess)
        {
            return false;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, Group(organizationId), Context.ConnectionAborted);
        return true;
    }

    public Task LeaveOrganization(Guid organizationId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(organizationId), Context.ConnectionAborted);
}

internal sealed class SignalRInboxNotifier(IHubContext<InboxHub> hub) : IInboxNotifier
{
    public Task ConversationChangedAsync(Guid organizationId, Guid conversationId, CancellationToken cancellationToken) =>
        hub.Clients.Group(InboxHub.Group(organizationId)).SendAsync("conversationChanged", conversationId, cancellationToken);

    public Task CustomerMessageAsync(Guid organizationId, Guid conversationId, string customerName, CancellationToken cancellationToken) =>
        hub.Clients.Group(InboxHub.Group(organizationId)).SendAsync("customerMessage", conversationId, customerName, cancellationToken);
}
