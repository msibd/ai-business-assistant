using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Domain.Messaging;

namespace MSI.AI.BusinessAssistant.Application.Features.Messaging;

/// <summary>
/// Sends one already-saved outbound message (staff or AI) through Messenger and records the outcome:
/// sent → conversation preview updated; failed → error code kept; expired token → channel marked for reconnect.
/// One place for this logic, so staff replies and AI replies behave the same. The caller saves the changes.
/// </summary>
public sealed class OutboundMessenger(
    IAppDbContext db,
    IMessengerClient messenger,
    ITokenProtector tokens,
    AuditTrail audit,
    TimeProvider clock)
{
    public bool IsAvailable => messenger.IsConfigured && tokens.IsConfigured;

    public async Task<SendResult> SendAsync(Conversation conversation, Message message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(message);
        var now = clock.GetUtcNow();
        var channel = await db.ChannelConnections.SingleAsync(c => c.Id == conversation.ChannelConnectionId, ct);
        SendResult result;
        if (!channel.IsActive || !IsAvailable)
        {
            result = new SendResult(null, SendFailure.InvalidToken, "channel_unavailable");
        }
        else
        {
            var psid = await db.CustomerChannelIdentities.Where(i => i.Id == conversation.CustomerIdentityId)
                .Select(i => i.ExternalUserId).SingleAsync(ct);
            try
            {
                var token = tokens.Unprotect(channel.AccessTokenCiphertext, channel.TokenKeyVersion);
                result = await messenger.SendTextAsync(channel.ExternalId, token, psid, message.Text!, ct);
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or InvalidOperationException)
            {
                // The stored token cannot be read (key removed or data damaged): the Page has to be connected again.
                result = new SendResult(null, SendFailure.InvalidToken, "token_unreadable");
            }
        }

        if (result.IsSuccess)
        {
            message.MarkSent(result.MessageId!);
            conversation.BusinessMessaged(now, message.Preview, now);
        }
        else
        {
            message.MarkFailed(result.ErrorCode ?? "send_failed");
            if (result.Failure == SendFailure.InvalidToken && channel.IsActive && IsAvailable)
            {
                channel.MarkTokenInvalid(now);
            }
        }

        audit.Record(result.IsSuccess ? "message.sent" : "message.send_failed", conversation.OrganizationId, "message",
            message.Id, new { conversationId = conversation.Id, sender = message.SenderType.ToString(), result.ErrorCode });
        return result;
    }
}
