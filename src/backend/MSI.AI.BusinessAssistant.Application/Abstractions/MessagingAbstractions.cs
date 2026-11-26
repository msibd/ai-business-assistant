using MSI.AI.BusinessAssistant.Domain.Platform;

namespace MSI.AI.BusinessAssistant.Application.Abstractions;

/// <summary>Encrypts channel access tokens at rest (AES-256-GCM with a versioned key from secrets).</summary>
public interface ITokenProtector
{
    bool IsConfigured { get; }

    (byte[] Ciphertext, short KeyVersion) Protect(string token);

    string Unprotect(byte[] ciphertext, short keyVersion);
}

public sealed record FacebookPageInfo(string Id, string Name, string AccessToken, IReadOnlyList<string> Tasks);

public enum SendFailure
{
    None,

    /// <summary>The Page token expired or was revoked (Graph error 190): the Page must be reconnected.</summary>
    InvalidToken,

    /// <summary>Outside the messaging window or the person cannot be reached (Graph 10, 551, 1545041).</summary>
    NotAllowed,

    RateLimited,
    Other,
}

public sealed record SendResult(string? MessageId, SendFailure Failure, string? ErrorCode)
{
    public bool IsSuccess => Failure == SendFailure.None;
}

/// <summary>Meta Graph API calls for Facebook Pages and Messenger. Tokens never leave the server.</summary>
public interface IMessengerClient
{
    bool IsConfigured { get; }

    /// <summary>Short-lived user token from Facebook Login → long-lived user token (used once, never stored).</summary>
    Task<string> ExchangeUserTokenAsync(string shortLivedUserToken, CancellationToken cancellationToken);

    /// <summary>Pages the user manages, with their Page access tokens.</summary>
    Task<IReadOnlyList<FacebookPageInfo>> GetPagesAsync(string userToken, CancellationToken cancellationToken);

    /// <summary>Subscribes our app to the Page's message webhooks (messages and echoes).</summary>
    Task SubscribeAppAsync(string pageId, string pageToken, CancellationToken cancellationToken);

    Task UnsubscribeAppAsync(string pageId, string pageToken, CancellationToken cancellationToken);

    Task<SendResult> SendTextAsync(string pageId, string pageToken, string recipientPsid, string text,
        CancellationToken cancellationToken);

    /// <summary>Best-effort display name for a PSID; null when not available.</summary>
    Task<string?> GetUserNameAsync(string psid, string pageToken, CancellationToken cancellationToken);
}

/// <summary>Pushes "something changed" to dashboards (SignalR). Payloads carry ids only.</summary>
public interface IInboxNotifier
{
    Task ConversationChangedAsync(Guid organizationId, Guid conversationId, CancellationToken cancellationToken);

    /// <summary>
    /// A customer sent a new message (drives the inbox sound and desktop notification). Carries the customer's display
    /// name only — never message text, so nothing private appears on a shared reception screen.
    /// </summary>
    Task CustomerMessageAsync(Guid organizationId, Guid conversationId, string customerName, CancellationToken cancellationToken);
}

/// <summary>A background job type. The worker runs it inside its own DI scope with the job's tenant set.</summary>
public interface IJobHandler
{
    string Type { get; }

    Task HandleAsync(Job job, CancellationToken ct);
}

public sealed class MetaNotConfiguredException() : InvalidOperationException("Meta app settings are missing.");
