using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Domain.Messaging;
using MSI.AI.BusinessAssistant.Domain.Organizations;
using MSI.AI.BusinessAssistant.Domain.Platform;

namespace MSI.AI.BusinessAssistant.Application.Features.Messaging;

/// <summary>Meta webhook signature: X-Hub-Signature-256 = "sha256=" + hex(HMAC-SHA256(appSecret, rawBody)).</summary>
public static class MetaSignature
{
    public static bool IsValid(string appSecret, ReadOnlySpan<byte> rawBody, string? header)
    {
        const string prefix = "sha256=";
        if (string.IsNullOrEmpty(appSecret) || header is null || !header.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        byte[] provided;
        try
        {
            provided = Convert.FromHexString(header.AsSpan(prefix.Length));
        }
        catch (FormatException)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(appSecret), rawBody);
        return CryptographicOperations.FixedTimeEquals(expected, provided); // constant time
    }
}

public static class JobTypes
{
    public const string ProcessMessengerEvent = "process_messenger_event";
    public const string AiReply = "ai_reply";
}

/// <summary>
/// Stores each Messenger message event (one row per mid) and queues a job, then the endpoint answers 200
/// quickly (Meta expects a reply within seconds). Duplicate deliveries are filtered by the unique
/// (provider, event_key) index; anything we do not handle yet (reads, deliveries) is ignored.
/// </summary>
public sealed class MessengerWebhookIngest(IAppDbContext db, TimeProvider clock)
{
    public const string Provider = "facebook_page";

    public async Task<int> IngestAsync(string rawJson, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;
        if (!root.TryGetProperty("object", out var obj) || obj.GetString() != "page" || !root.TryGetProperty("entry", out var entries))
        {
            return 0;
        }

        var now = clock.GetUtcNow();
        var events = new List<InboundWebhookEvent>();
        foreach (var entry in entries.EnumerateArray())
        {
            var pageId = entry.TryGetProperty("id", out var id) ? id.GetString() : null;
            if (pageId is null || !entry.TryGetProperty("messaging", out var messaging))
            {
                continue;
            }

            foreach (var item in messaging.EnumerateArray())
            {
                if (item.TryGetProperty("message", out var message) && message.TryGetProperty("mid", out var mid) && mid.GetString() is { Length: > 0 } key)
                {
                    events.Add(InboundWebhookEvent.Receive(Provider, key, pageId, item.GetRawText(), now));
                }
                else if (MessengerReceipt.TryParse(item.GetRawText()) is { } receipt)
                {
                    // Receipts have no mid: the (kind, customer, watermark) triple identifies a delivery from Meta.
                    events.Add(InboundWebhookEvent.Receive(Provider, receipt.EventKey(pageId), pageId, item.GetRawText(), now));
                }
            }
        }

        if (events.Count == 0)
        {
            return 0;
        }

        var keys = events.Select(e => e.EventKey).ToList();
        var known = await db.InboundWebhookEvents
            .Where(e => e.Provider == Provider && keys.Contains(e.EventKey))
            .Select(e => e.EventKey).ToListAsync(ct);
        var fresh = events.Where(e => !known.Contains(e.EventKey)).DistinctBy(e => e.EventKey).ToList();
        foreach (var e in fresh)
        {
            db.InboundWebhookEvents.Add(e);
            db.Jobs.Add(Job.Enqueue(JobTypes.ProcessMessengerEvent, JsonSerializer.Serialize(new { eventId = e.Id }), now));
        }

        // A concurrent duplicate delivery makes this throw (unique index); Meta then retries and the
        // retry finds the events already stored.
        await db.SaveChangesAsync(ct);
        return fresh.Count;
    }
}

/// <summary>
/// Turns one stored Messenger event into customer, conversation and message rows for the right tenant.
/// The tenant is resolved from the Page id, so the channel lookup bypasses the tenant filter on purpose.
/// </summary>
public sealed class MessengerEventProcessor(
    IAppDbContext db,
    ITenantContext tenant,
    IMessengerClient messenger,
    ITokenProtector tokens,
    IInboxNotifier notifier,
    AiAgents.AiReplyScheduler aiScheduler,
    TimeProvider clock) : IJobHandler
{
    public string Type => JobTypes.ProcessMessengerEvent;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var eventId = JsonDocument.Parse(job.Payload).RootElement.GetProperty("eventId").GetGuid();
        var stored = await db.InboundWebhookEvents.SingleAsync(e => e.Id == eventId, ct);
        if (stored.Status is WebhookEventStatus.Done or WebhookEventStatus.Ignored)
        {
            return;
        }

        var now = clock.GetUtcNow();
        var channel = await db.ChannelConnections
            .IgnoreQueryFilters([QueryFilterNames.Tenant])
            .SingleOrDefaultAsync(c => c.Provider == ChannelProvider.FacebookPage && c.ExternalId == stored.ExternalAccountId
                                       && c.Status == ChannelStatus.Active, ct);
        if (channel is null)
        {
            stored.Ignore("No active connection for this Page.", now);
            await db.SaveChangesAsync(ct);
            return;
        }

        tenant.Set(channel.OrganizationId, OrganizationRole.Owner); // system work inside this tenant

        if (MessengerReceipt.TryParse(stored.Payload) is { } receipt)
        {
            await ApplyReceiptAsync(channel, receipt, stored, now, ct);
            return;
        }

        var parsed = MessengerEvent.Parse(stored.Payload);
        var psid = parsed.IsEcho ? parsed.RecipientId : parsed.SenderId;
        if (await db.Messages.AnyAsync(m => m.ExternalId == parsed.Mid, ct))
        {
            stored.Processed(channel.OrganizationId, now); // e.g. the echo of a reply we sent ourselves
            await db.SaveChangesAsync(ct);
            return;
        }

        var identity = await db.CustomerChannelIdentities
            .SingleOrDefaultAsync(i => i.ChannelConnectionId == channel.Id && i.ExternalUserId == psid, ct);
        Customer customer;
        if (identity is null)
        {
            var name = parsed.IsEcho ? null : await TryGetNameAsync(channel, psid, ct);
            customer = Customer.FirstContact(channel.OrganizationId, name ?? "Messenger user", now);
            identity = CustomerChannelIdentity.Create(customer, channel, psid, name, now);
            db.Customers.Add(customer);
            db.CustomerChannelIdentities.Add(identity);
        }
        else
        {
            customer = await db.Customers.SingleAsync(c => c.Id == identity.CustomerId, ct);
        }

        var conversation = await db.Conversations
            .Where(c => c.CustomerIdentityId == identity.Id)
            .OrderByDescending(c => c.LastMessageAt)
            .FirstOrDefaultAsync(ct);
        var agentOn = await db.AiAgents.AnyAsync(a => a.IsEnabled, ct);
        if (conversation is null)
        {
            conversation = Conversation.Start(identity, parsed.SentAt);
            if (agentOn)
            {
                conversation.ReturnToAi(now); // D24: new conversations start with the AI when the business has it on
            }

            db.Conversations.Add(conversation);
        }
        else if (conversation.Status == ConversationStatus.Closed && !parsed.IsEcho)
        {
            conversation.Reopen(now);
        }

        var message = parsed.IsEcho
            ? Message.Echo(conversation, parsed.Mid, parsed.Text, parsed.Attachments, parsed.SentAt, now)
            : Message.Inbound(conversation, parsed.Mid, parsed.Text, parsed.Attachments, parsed.SentAt, now);
        db.Messages.Add(message);
        var preview = message.Preview ?? (parsed.Attachments.Count > 0 ? $"[{parsed.Attachments[0].Type}]" : null);
        if (parsed.IsEcho)
        {
            conversation.BusinessMessaged(parsed.SentAt, preview, now);
        }
        else
        {
            conversation.CustomerMessaged(parsed.SentAt, preview, now);
            customer.Seen(parsed.SentAt);
            if (agentOn && conversation.HandlingMode == HandlingMode.Ai)
            {
                await aiScheduler.ScheduleAsync(conversation, ct);
            }
        }

        stored.Processed(channel.OrganizationId, now);
        await db.SaveChangesAsync(ct);
        await notifier.ConversationChangedAsync(channel.OrganizationId, conversation.Id, ct);
        if (!parsed.IsEcho)
        {
            await notifier.CustomerMessageAsync(channel.OrganizationId, conversation.Id, customer.DisplayName, ct);
        }
    }

    /// <summary>Delivery/read receipt: moves the conversation's watermark. Unknown customers are ignored (nothing to mark).</summary>
    private async Task ApplyReceiptAsync(ChannelConnection channel, MessengerReceipt receipt, InboundWebhookEvent stored,
        DateTimeOffset now, CancellationToken ct)
    {
        var identity = await db.CustomerChannelIdentities
            .SingleOrDefaultAsync(i => i.ChannelConnectionId == channel.Id && i.ExternalUserId == receipt.CustomerId, ct);
        var conversation = identity is null
            ? null
            : await db.Conversations.Where(c => c.CustomerIdentityId == identity.Id).OrderByDescending(c => c.LastMessageAt).FirstOrDefaultAsync(ct);
        if (conversation is null)
        {
            stored.Ignore("Receipt for an unknown conversation.", now);
            await db.SaveChangesAsync(ct);
            return;
        }

        if (receipt.IsRead)
        {
            conversation.CustomerReadUpToMoment(receipt.Watermark, now);
        }
        else
        {
            conversation.CustomerReceivedUpTo(receipt.Watermark, now);
        }

        stored.Processed(channel.OrganizationId, now);
        await db.SaveChangesAsync(ct);
        await notifier.ConversationChangedAsync(channel.OrganizationId, conversation.Id, ct);
    }

    private async Task<string?> TryGetNameAsync(ChannelConnection channel, string psid, CancellationToken ct)
    {
        if (!messenger.IsConfigured || !tokens.IsConfigured)
        {
            return null;
        }

        try
        {
            var token = tokens.Unprotect(channel.AccessTokenCiphertext, channel.TokenKeyVersion);
            return await messenger.GetUserNameAsync(psid, token, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Security.Cryptography.CryptographicException
                                       or InvalidOperationException
                                       || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            // The name is a nicety; never block the patient's message on it (Graph down or slow, token unreadable
            // after a key problem). A broken token still surfaces when an agent replies (channel marked for reconnect).
            return null;
        }
    }
}

/// <summary>
/// A Messenger delivery or read receipt: <c>{"sender":{"id":PSID},"delivery":{"watermark":ms}}</c> or
/// <c>{"sender":{"id":PSID},"read":{"watermark":ms}}</c>. Everything the Page sent up to the watermark was
/// delivered / read.
/// </summary>
public sealed record MessengerReceipt(string CustomerId, bool IsRead, DateTimeOffset Watermark)
{
    public string EventKey(string pageId) =>
        $"{(IsRead ? "read" : "delivery")}:{pageId}:{CustomerId}:{Watermark.ToUnixTimeMilliseconds()}";

    public static MessengerReceipt? TryParse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var item = doc.RootElement;
        if (item.TryGetProperty("message", out _)
            || !item.TryGetProperty("sender", out var sender) || !sender.TryGetProperty("id", out var id) || id.GetString() is not { Length: > 0 } psid)
        {
            return null;
        }

        var isRead = item.TryGetProperty("read", out var body);
        if (!isRead && !item.TryGetProperty("delivery", out body))
        {
            return null;
        }

        return body.ValueKind == JsonValueKind.Object && body.TryGetProperty("watermark", out var w) && w.TryGetInt64(out var ms) && ms > 0
            ? new MessengerReceipt(psid, isRead, DateTimeOffset.FromUnixTimeMilliseconds(ms))
            : null;
    }
}

/// <summary>The parts of a Messenger "messaging" item we use.</summary>
public sealed record MessengerEvent(string SenderId, string RecipientId, string Mid, string? Text,
    IReadOnlyList<MessageAttachment> Attachments, bool IsEcho, DateTimeOffset SentAt)
{
    public static MessengerEvent Parse(string json)
    {
        var item = JsonDocument.Parse(json).RootElement;
        var message = item.GetProperty("message");
        var attachments = new List<MessageAttachment>();
        if (message.TryGetProperty("attachments", out var list))
        {
            foreach (var a in list.EnumerateArray())
            {
                var type = a.TryGetProperty("type", out var t) ? t.GetString() ?? "file" : "file";
                var url = a.TryGetProperty("payload", out var p) && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("url", out var u)
                    ? u.GetString()
                    : null;
                attachments.Add(new MessageAttachment(type, url));
            }
        }

        return new MessengerEvent(
            item.GetProperty("sender").GetProperty("id").GetString()!,
            item.GetProperty("recipient").GetProperty("id").GetString()!,
            message.GetProperty("mid").GetString()!,
            message.TryGetProperty("text", out var text) ? text.GetString() : null,
            attachments,
            message.TryGetProperty("is_echo", out var echo) && echo.GetBoolean(),
            item.TryGetProperty("timestamp", out var ts) ? DateTimeOffset.FromUnixTimeMilliseconds(ts.GetInt64()) : DateTimeOffset.UtcNow);
    }
}
