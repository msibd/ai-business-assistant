using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Application.Features.Healthcare;
using MSI.AI.BusinessAssistant.Domain.Messaging;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Application.Features.Messaging;

public sealed record ConversationListItem(
    Guid Id, Guid CustomerId, string CustomerName, Guid ChannelId, string ChannelName, string Status, string HandlingMode,
    Guid? AssignedMemberId, string? AssignedName, string? LastMessagePreview, DateTimeOffset LastMessageAt, int UnreadCount,
    bool CanReply, DateTimeOffset? ReplyWindowEndsAt, string? HandoffReason);

/// <summary><c>Receipt</c>: "delivered" / "read" for business messages the customer's Messenger confirmed, else null.</summary>
public sealed record MessageDto(
    Guid Id, string Direction, string SenderType, string? SenderName, string? Text, IReadOnlyList<MessageAttachment> Attachments,
    string DeliveryStatus, string? ErrorCode, DateTimeOffset SentAt, string? Receipt = null);

public sealed record CustomerDto(Guid Id, string DisplayName, string? Phone, string? Notes, IReadOnlyList<string> Tags,
    DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt);

public sealed record ReplyRequest(string Text);

public sealed record AssignRequest(Guid? MemberId);

public sealed record UpdateCustomerRequest(string DisplayName, string? Phone, string? Notes, IReadOnlyList<string>? Tags);

public sealed class ReplyRequestValidator : AbstractValidator<ReplyRequest>
{
    public ReplyRequestValidator() => RuleFor(x => x.Text).NotEmpty().MaximumLength(Message.OutboundTextMaxLength);
}

public sealed class UpdateCustomerRequestValidator : AbstractValidator<UpdateCustomerRequest>
{
    public UpdateCustomerRequestValidator()
    {
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Phone).Must(p => p is null || BangladeshPhone.Normalize(p) is not null)
            .WithMessage("Use a Bangladeshi mobile number, e.g. 01712345678.");
        RuleFor(x => x.Notes).MaximumLength(Customer.NotesMaxLength);
        RuleFor(x => x.Tags).Must(t => t is null || t.Count <= 20).WithMessage("At most 20 tags.");
        RuleForEach(x => x.Tags).NotEmpty().MaximumLength(50);
    }
}

internal static class InboxErrors
{
    public static readonly Error WindowClosed = Error.Conflict("reply_window_closed",
        "Messenger only allows replies within 24 hours of the customer's last message.");

    public static readonly Error ChannelUnavailable = Error.Conflict("channel_unavailable",
        "This Page is disconnected or its access expired. Reconnect the Page to reply.");

    public static readonly Error SendFailed = Error.Conflict("send_failed", "Facebook did not accept the message. Try again.");
}

/// <summary>The shared inbox: list, read, assign, close and reply. Runs after TenantAccess.</summary>
public sealed class InboxHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    IMessengerClient messenger,
    ITokenProtector tokens,
    IInboxNotifier notifier,
    OutboundMessenger outbound,
    AuditTrail audit,
    TimeProvider clock)
{
    public const int PageSize = 50;

    /// <summary>Newest activity first. Paging: pass the last item's LastMessageAt as <paramref name="before"/>.</summary>
    public async Task<Result<IReadOnlyList<ConversationListItem>>> ListAsync(string? status, bool mine, DateTimeOffset? before,
        CancellationToken ct)
    {
        var memberId = await CurrentMemberIdAsync(ct);
        var query = db.Conversations.AsQueryable();
        query = status switch
        {
            "open" => query.Where(c => c.Status == ConversationStatus.Open),
            "closed" => query.Where(c => c.Status == ConversationStatus.Closed),
            "unread" => query.Where(c => c.UnreadCount > 0),
            _ => query,
        };
        if (mine)
        {
            query = query.Where(c => c.AssignedMemberId == memberId);
        }

        if (before is { } b)
        {
            query = query.Where(c => c.LastMessageAt < b);
        }

        var now = clock.GetUtcNow();
        var rows = await (
                from c in query
                join cu in db.Customers on c.CustomerId equals cu.Id
                join ch in db.ChannelConnections on c.ChannelConnectionId equals ch.Id
                join m in db.OrganizationMembers on c.AssignedMemberId equals (Guid?)m.Id into members
                from m in members.DefaultIfEmpty()
                join u in db.Users on m.UserId equals u.Id into users
                from u in users.DefaultIfEmpty()
                orderby c.LastMessageAt descending
                select new { c, CustomerName = cu.DisplayName, ChannelName = ch.DisplayName, AssignedName = u == null ? null : u.FullName })
            .Take(PageSize)
            .ToListAsync(ct);

        return rows.Select(x => new ConversationListItem(
            x.c.Id, x.c.CustomerId, x.CustomerName, x.c.ChannelConnectionId, x.ChannelName, Text(x.c.Status), Text(x.c.HandlingMode),
            x.c.AssignedMemberId, x.AssignedName, x.c.LastMessagePreview, x.c.LastMessageAt, x.c.UnreadCount,
            x.c.CanReply(now), x.c.LastCustomerMessageAt + Conversation.ReplyWindow, x.c.HandoffReason)).ToList();
    }

    /// <summary>Open conversations with unread customer messages (the inbox badge in the menu).</summary>
    public async Task<Result<int>> UnreadCountAsync(CancellationToken ct) =>
        await db.Conversations.CountAsync(c => c.Status == ConversationStatus.Open && c.UnreadCount > 0, ct);

    public async Task<Result<ConversationListItem>> GetAsync(Guid id, CancellationToken ct)
    {
        var all = await ListOneAsync(id, ct);
        return all is null ? Error.NotFound() : all;
    }

    public async Task<Result<IReadOnlyList<MessageDto>>> MessagesAsync(Guid conversationId, DateTimeOffset? before, CancellationToken ct)
    {
        var conversation = await db.Conversations.AsNoTracking().SingleOrDefaultAsync(c => c.Id == conversationId, ct);
        if (conversation is null)
        {
            return Error.NotFound();
        }

        var rows = await (
                from m in db.Messages.Where(m => m.ConversationId == conversationId && (before == null || m.SentAt < before))
                join mem in db.OrganizationMembers on m.SenderMemberId equals (Guid?)mem.Id into members
                from mem in members.DefaultIfEmpty()
                join u in db.Users on mem.UserId equals u.Id into users
                from u in users.DefaultIfEmpty()
                orderby m.SentAt descending
                select new { m, SenderName = u == null ? null : u.FullName })
            .Take(PageSize)
            .ToListAsync(ct);

        return rows.OrderBy(x => x.m.SentAt).Select(x => new MessageDto(x.m.Id, Text(x.m.Direction), Text(x.m.SenderType),
            x.SenderName, x.m.Text, x.m.Attachments, Text(x.m.DeliveryStatus), x.m.ErrorCode, x.m.SentAt,
            x.m.Direction == MessageDirection.Outbound && x.m.DeliveryStatus == DeliveryStatus.Sent
                ? conversation.ReceiptFor(x.m.SentAt)
                : null)).ToList();
    }

    public async Task<Result> MarkReadAsync(Guid id, CancellationToken ct)
    {
        var conversation = await db.Conversations.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (conversation is null)
        {
            return Error.NotFound();
        }

        conversation.MarkRead(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        await notifier.ConversationChangedAsync(conversation.OrganizationId, conversation.Id, ct);
        return Result.Success();
    }

    /// <summary>Agents may assign to themselves or unassign themselves; admins may assign anyone in the clinic.</summary>
    public async Task<Result<ConversationListItem>> AssignAsync(Guid id, AssignRequest r, CancellationToken ct)
    {
        var conversation = await db.Conversations.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (conversation is null)
        {
            return Error.NotFound();
        }

        var me = await CurrentMemberIdAsync(ct);
        var isAdmin = tenant.Role >= OrganizationRole.Admin;
        if (!isAdmin && r.MemberId != me && !(r.MemberId is null && conversation.AssignedMemberId == me))
        {
            return Error.Forbidden();
        }

        if (r.MemberId is { } target && !await db.OrganizationMembers.AnyAsync(m => m.Id == target && m.Status == MemberStatus.Active, ct))
        {
            return Error.Validation("member_not_found", "Choose a team member.", "memberId");
        }

        conversation.AssignTo(r.MemberId, clock.GetUtcNow());
        audit.Record("conversation.assigned", conversation.OrganizationId, "conversation", conversation.Id, new { r.MemberId });
        await db.SaveChangesAsync(ct);
        await notifier.ConversationChangedAsync(conversation.OrganizationId, conversation.Id, ct);
        return (await GetAsync(id, ct)).Value;
    }

    /// <summary>"Take over" (AI stops for this conversation) or "return to AI". Staff action, audited.</summary>
    public async Task<Result<ConversationListItem>> SetHandlingAsync(Guid id, bool ai, CancellationToken ct)
    {
        var conversation = await db.Conversations.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (conversation is null)
        {
            return Error.NotFound();
        }

        var now = clock.GetUtcNow();
        if (ai)
        {
            conversation.ReturnToAi(now);
        }
        else
        {
            conversation.HandOff("staff_takeover", now);
        }

        audit.Record(ai ? "conversation.returned_to_ai" : "conversation.taken_over", conversation.OrganizationId,
            "conversation", conversation.Id);
        await db.SaveChangesAsync(ct);
        await notifier.ConversationChangedAsync(conversation.OrganizationId, conversation.Id, ct);
        return (await GetAsync(id, ct)).Value;
    }

    public async Task<Result<ConversationListItem>> SetOpenAsync(Guid id, bool open, CancellationToken ct)
    {
        var conversation = await db.Conversations.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (conversation is null)
        {
            return Error.NotFound();
        }

        if (open)
        {
            conversation.Reopen(clock.GetUtcNow());
        }
        else
        {
            conversation.Close(clock.GetUtcNow());
        }

        await db.SaveChangesAsync(ct);
        await notifier.ConversationChangedAsync(conversation.OrganizationId, conversation.Id, ct);
        return (await GetAsync(id, ct)).Value;
    }

    /// <summary>
    /// Sends an agent reply through the Page. The message is saved as queued first (with an idempotency key,
    /// so a retried request does not send twice), then sent, then marked sent or failed.
    /// </summary>
    public async Task<Result<MessageDto>> ReplyAsync(Guid conversationId, ReplyRequest r, string? idempotencyKey, CancellationToken ct)
    {
        var conversation = await db.Conversations.SingleOrDefaultAsync(c => c.Id == conversationId, ct);
        if (conversation is null)
        {
            return Error.NotFound();
        }

        var key = string.IsNullOrWhiteSpace(idempotencyKey) ? Guid.NewGuid().ToString("N") : idempotencyKey.Trim();
        var existing = await db.Messages.SingleOrDefaultAsync(m => m.IdempotencyKey == key, ct);
        if (existing is not null)
        {
            return await ToDtoAsync(existing, ct);
        }

        var now = clock.GetUtcNow();
        if (!conversation.CanReply(now))
        {
            return InboxErrors.WindowClosed;
        }

        var channel = await db.ChannelConnections.SingleAsync(c => c.Id == conversation.ChannelConnectionId, ct);
        if (!channel.IsActive || !messenger.IsConfigured || !tokens.IsConfigured)
        {
            return InboxErrors.ChannelUnavailable;
        }

        var memberId = await CurrentMemberIdAsync(ct) ?? throw new InvalidOperationException("Caller is not a member.");
        var message = Message.AgentReply(conversation, memberId, r.Text.Trim(), key, now);
        db.Messages.Add(message);
        await db.SaveChangesAsync(ct);

        var result = await outbound.SendAsync(conversation, message, ct);
        await db.SaveChangesAsync(ct);
        await notifier.ConversationChangedAsync(conversation.OrganizationId, conversation.Id, ct);

        return result.IsSuccess
            ? await ToDtoAsync(message, ct)
            : result.Failure == SendFailure.InvalidToken ? InboxErrors.ChannelUnavailable
            : result.Failure == SendFailure.NotAllowed ? InboxErrors.WindowClosed
            : InboxErrors.SendFailed;
    }

    public async Task<Result<CustomerDto>> GetCustomerAsync(Guid id, CancellationToken ct)
    {
        var c = await db.Customers.SingleOrDefaultAsync(x => x.Id == id, ct);
        return c is null ? Error.NotFound() : ToDto(c);
    }

    public async Task<Result<CustomerDto>> UpdateCustomerAsync(Guid id, UpdateCustomerRequest r, CancellationToken ct)
    {
        var c = await db.Customers.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (c is null)
        {
            return Error.NotFound();
        }

        c.UpdateDetails(r.DisplayName, BangladeshPhone.Normalize(r.Phone), r.Notes, r.Tags ?? []);
        audit.Record("customer.updated", c.OrganizationId, "customer", c.Id);
        await db.SaveChangesAsync(ct);
        return ToDto(c);
    }

    private static CustomerDto ToDto(Customer c) => new(c.Id, c.DisplayName, c.Phone, c.Notes, c.Tags, c.FirstSeenAt, c.LastSeenAt);

    private async Task<ConversationListItem?> ListOneAsync(Guid id, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var x = await (
                from c in db.Conversations.Where(c => c.Id == id)
                join cu in db.Customers on c.CustomerId equals cu.Id
                join ch in db.ChannelConnections on c.ChannelConnectionId equals ch.Id
                join m in db.OrganizationMembers on c.AssignedMemberId equals (Guid?)m.Id into members
                from m in members.DefaultIfEmpty()
                join u in db.Users on m.UserId equals u.Id into users
                from u in users.DefaultIfEmpty()
                select new { c, CustomerName = cu.DisplayName, ChannelName = ch.DisplayName, AssignedName = u == null ? null : u.FullName })
            .SingleOrDefaultAsync(ct);
        return x is null
            ? null
            : new ConversationListItem(x.c.Id, x.c.CustomerId, x.CustomerName, x.c.ChannelConnectionId, x.ChannelName, Text(x.c.Status),
                Text(x.c.HandlingMode), x.c.AssignedMemberId, x.AssignedName, x.c.LastMessagePreview, x.c.LastMessageAt,
                x.c.UnreadCount, x.c.CanReply(now), x.c.LastCustomerMessageAt + Conversation.ReplyWindow, x.c.HandoffReason);
    }

    private async Task<MessageDto> ToDtoAsync(Message m, CancellationToken ct)
    {
        var name = m.SenderMemberId is { } memberId
            ? await (from mem in db.OrganizationMembers where mem.Id == memberId
                     join u in db.Users on mem.UserId equals u.Id
                     select u.FullName).SingleOrDefaultAsync(ct)
            : null;
        return new MessageDto(m.Id, Text(m.Direction), Text(m.SenderType), name, m.Text, m.Attachments, Text(m.DeliveryStatus),
            m.ErrorCode, m.SentAt);
    }

    private async Task<Guid?> CurrentMemberIdAsync(CancellationToken ct) =>
        await db.OrganizationMembers.Where(m => m.UserId == currentUser.UserId).Select(m => (Guid?)m.Id).SingleOrDefaultAsync(ct);

    private static string Text<TEnum>(TEnum value) where TEnum : struct, Enum => HealthcareText.Snake(value);
}
