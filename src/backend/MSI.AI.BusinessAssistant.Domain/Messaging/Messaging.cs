using MSI.AI.BusinessAssistant.Domain.Common;

namespace MSI.AI.BusinessAssistant.Domain.Messaging;

public enum ChannelProvider
{
    FacebookPage,
}

public enum ChannelStatus
{
    Active,
    TokenInvalid,
    Disconnected,
}

/// <summary>
/// A connected channel (a Facebook Page now; WhatsApp/Instagram later). The access token is stored encrypted
/// (AES-GCM, versioned key) and is never returned by the API, logged or put into jobs.
/// </summary>
public sealed class ChannelConnection : Entity, ITenantOwned
{
    private ChannelConnection()
    {
    }

    public Guid OrganizationId { get; private set; }
    public ChannelProvider Provider { get; private set; }
    public string ExternalId { get; private set; } = string.Empty;
    public string DisplayName { get; private set; } = string.Empty;
    public byte[] AccessTokenCiphertext { get; private set; } = [];
    public short TokenKeyVersion { get; private set; }
    public ChannelStatus Status { get; private set; } = ChannelStatus.Active;
    public Guid? ConnectedByUserId { get; private set; }
    public DateTimeOffset? LastVerifiedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static ChannelConnection ConnectFacebookPage(Guid organizationId, string pageId, string pageName,
        byte[] tokenCiphertext, short keyVersion, Guid connectedBy, DateTimeOffset now) => new()
    {
        OrganizationId = organizationId,
        Provider = ChannelProvider.FacebookPage,
        ExternalId = pageId,
        DisplayName = pageName,
        AccessTokenCiphertext = tokenCiphertext,
        TokenKeyVersion = keyVersion,
        ConnectedByUserId = connectedBy,
        LastVerifiedAt = now,
        CreatedAt = now,
        UpdatedAt = now,
    };

    public bool IsActive => Status == ChannelStatus.Active;

    /// <summary>Reconnecting the same Page (new token, possibly renamed).</summary>
    public void Reconnect(string pageName, byte[] tokenCiphertext, short keyVersion, Guid connectedBy, DateTimeOffset now)
    {
        DisplayName = pageName;
        AccessTokenCiphertext = tokenCiphertext;
        TokenKeyVersion = keyVersion;
        ConnectedByUserId = connectedBy;
        Status = ChannelStatus.Active;
        LastVerifiedAt = now;
        UpdatedAt = now;
    }

    /// <summary>The token is wiped on disconnect; history (conversations) stays until retention removes it.</summary>
    public void Disconnect(DateTimeOffset now)
    {
        Status = ChannelStatus.Disconnected;
        AccessTokenCiphertext = [];
        UpdatedAt = now;
    }

    public void MarkTokenInvalid(DateTimeOffset now)
    {
        Status = ChannelStatus.TokenInvalid;
        UpdatedAt = now;
    }
}

/// <summary>A person who contacts the business. One customer can have identities on several channels.</summary>
public sealed class Customer : Entity, ITenantOwned
{
    public const int NotesMaxLength = 2000;

    private Customer()
    {
    }

    public Guid OrganizationId { get; private set; }
    public string DisplayName { get; private set; } = string.Empty;
    public string? Phone { get; private set; }
    public string? Notes { get; private set; }
    public List<string> Tags { get; private set; } = [];
    public DateTimeOffset FirstSeenAt { get; private set; }
    public DateTimeOffset LastSeenAt { get; private set; }

    public static Customer FirstContact(Guid organizationId, string displayName, DateTimeOffset now) => new()
    {
        OrganizationId = organizationId,
        DisplayName = displayName,
        FirstSeenAt = now,
        LastSeenAt = now,
        CreatedAt = now,
    };

    public void Seen(DateTimeOffset at)
    {
        if (at > LastSeenAt)
        {
            LastSeenAt = at;
        }
    }

    public void Rename(string displayName) => DisplayName = displayName;

    public void UpdateDetails(string displayName, string? phone, string? notes, IEnumerable<string> tags)
    {
        DisplayName = displayName.Trim();
        Phone = phone;
        Notes = notes;
        Tags = [.. tags.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct()];
    }
}

/// <summary>The customer's id on one channel (a Messenger PSID is page-scoped).</summary>
public sealed class CustomerChannelIdentity : Entity, ITenantOwned
{
    private CustomerChannelIdentity()
    {
    }

    public Guid OrganizationId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid ChannelConnectionId { get; private set; }
    public string ExternalUserId { get; private set; } = string.Empty;
    public string? ProfileName { get; private set; }

    public static CustomerChannelIdentity Create(Customer customer, ChannelConnection channel, string externalUserId,
        string? profileName, DateTimeOffset now) => new()
    {
        OrganizationId = customer.OrganizationId,
        CustomerId = customer.Id,
        ChannelConnectionId = channel.Id,
        ExternalUserId = externalUserId,
        ProfileName = profileName,
        CreatedAt = now,
    };

    public void SetProfileName(string name) => ProfileName = name;
}

public enum ConversationStatus
{
    Open,
    Closed,
}

/// <summary>Who answers: the AI (once the AI phase is built) or a person.</summary>
public enum HandlingMode
{
    Ai,
    Human,
}

public sealed class Conversation : Entity, ITenantOwned
{
    /// <summary>Messenger standard messaging window.</summary>
    public static readonly TimeSpan ReplyWindow = TimeSpan.FromHours(24);

    private Conversation()
    {
    }

    public Guid OrganizationId { get; private set; }
    public Guid ChannelConnectionId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid CustomerIdentityId { get; private set; }
    public ConversationStatus Status { get; private set; } = ConversationStatus.Open;

    /// <summary>
    /// Who answers. New conversations start with the AI only when the business has the AI switched on (D24);
    /// otherwise, and after any handoff, a person answers.
    /// </summary>
    public HandlingMode HandlingMode { get; private set; } = HandlingMode.Human;

    /// <summary>Why the AI handed over (shown to staff), e.g. medical_question, emergency, customer_asked.</summary>
    public string? HandoffReason { get; private set; }

    /// <summary>
    /// Messenger receipts as watermarks: every business message sent at or before this moment reached the customer's
    /// device / was seen. Meta reports receipts this way, so one value per conversation replaces per-message updates.
    /// </summary>
    public DateTimeOffset? CustomerDeliveredUpTo { get; private set; }

    public DateTimeOffset? CustomerReadUpTo { get; private set; }

    /// <summary>Moves the delivery watermark forward (receipts can arrive out of order; never move it back).</summary>
    public void CustomerReceivedUpTo(DateTimeOffset watermark, DateTimeOffset now)
    {
        if (CustomerDeliveredUpTo is null || watermark > CustomerDeliveredUpTo)
        {
            CustomerDeliveredUpTo = watermark;
            UpdatedAt = now;
        }
    }

    /// <summary>Moves the read watermark forward; anything read was also delivered.</summary>
    public void CustomerReadUpToMoment(DateTimeOffset watermark, DateTimeOffset now)
    {
        if (CustomerReadUpTo is null || watermark > CustomerReadUpTo)
        {
            CustomerReadUpTo = watermark;
            UpdatedAt = now;
        }

        CustomerReceivedUpTo(watermark, now);
    }

    /// <summary>"read", "delivered" or null for a business message sent at <paramref name="sentAt"/>.</summary>
    public string? ReceiptFor(DateTimeOffset sentAt) =>
        CustomerReadUpTo is { } read && sentAt <= read ? "read"
        : CustomerDeliveredUpTo is { } delivered && sentAt <= delivered ? "delivered"
        : null;

    public Guid? AssignedMemberId { get; private set; }
    public DateTimeOffset LastMessageAt { get; private set; }
    public DateTimeOffset? LastCustomerMessageAt { get; private set; }
    public string? LastMessagePreview { get; private set; }
    public int UnreadCount { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static Conversation Start(CustomerChannelIdentity identity, DateTimeOffset now) => new()
    {
        OrganizationId = identity.OrganizationId,
        ChannelConnectionId = identity.ChannelConnectionId,
        CustomerId = identity.CustomerId,
        CustomerIdentityId = identity.Id,
        LastMessageAt = now,
        CreatedAt = now,
        UpdatedAt = now,
    };

    public bool CanReply(DateTimeOffset now) =>
        LastCustomerMessageAt is { } last && now - last <= ReplyWindow;

    public void CustomerMessaged(DateTimeOffset sentAt, string? preview, DateTimeOffset now)
    {
        if (sentAt >= LastMessageAt)
        {
            LastMessageAt = sentAt;
            LastMessagePreview = preview;
        }

        if (LastCustomerMessageAt is null || sentAt > LastCustomerMessageAt)
        {
            LastCustomerMessageAt = sentAt;
        }

        UnreadCount++;
        Status = ConversationStatus.Open;
        UpdatedAt = now;
    }

    public void BusinessMessaged(DateTimeOffset sentAt, string? preview, DateTimeOffset now)
    {
        if (sentAt >= LastMessageAt)
        {
            LastMessageAt = sentAt;
            LastMessagePreview = preview;
        }

        UpdatedAt = now;
    }

    public void MarkRead(DateTimeOffset now)
    {
        UnreadCount = 0;
        UpdatedAt = now;
    }

    public void AssignTo(Guid? memberId, DateTimeOffset now)
    {
        AssignedMemberId = memberId;
        UpdatedAt = now;
    }

    /// <summary>The AI stops; a person continues. Staff see the reason.</summary>
    public void HandOff(string reason, DateTimeOffset now)
    {
        HandlingMode = HandlingMode.Human;
        HandoffReason = reason.Length > 50 ? reason[..50] : reason;
        UpdatedAt = now;
    }

    /// <summary>Staff give the conversation (back) to the AI.</summary>
    public void ReturnToAi(DateTimeOffset now)
    {
        HandlingMode = HandlingMode.Ai;
        HandoffReason = null;
        UpdatedAt = now;
    }

    public void Close(DateTimeOffset now)
    {
        Status = ConversationStatus.Closed;
        UpdatedAt = now;
    }

    public void Reopen(DateTimeOffset now)
    {
        Status = ConversationStatus.Open;
        UpdatedAt = now;
    }
}

public enum MessageDirection
{
    Inbound,
    Outbound,
}

public enum MessageSender
{
    Customer,
    Ai,
    Agent,

    /// <summary>Sent from outside our app (e.g. Meta Business Suite inbox), seen as an echo.</summary>
    Page,
}

public enum DeliveryStatus
{
    Received,
    Queued,
    Sent,
    Failed,
}

public sealed record MessageAttachment(string Type, string? Url);

public sealed class Message : Entity, ITenantOwned
{
    public const int TextMaxLength = 20_000;

    /// <summary>Messenger text messages are limited to 2000 characters.</summary>
    public const int OutboundTextMaxLength = 2000;

    private Message()
    {
    }

    public Guid OrganizationId { get; private set; }
    public Guid ConversationId { get; private set; }
    public MessageDirection Direction { get; private set; }
    public MessageSender SenderType { get; private set; }
    public Guid? SenderMemberId { get; private set; }
    public string? ExternalId { get; private set; }
    public string? Text { get; private set; }
    public List<MessageAttachment> Attachments { get; private set; } = [];
    public DeliveryStatus DeliveryStatus { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public string? ErrorCode { get; private set; }

    /// <summary>The AI run that produced this message (AI replies only); used for cost and quality review.</summary>
    public Guid? AiRunId { get; private set; }
    public DateTimeOffset SentAt { get; private set; }

    public static Message Inbound(Conversation conversation, string externalId, string? text,
        IEnumerable<MessageAttachment> attachments, DateTimeOffset sentAt, DateTimeOffset now) => new()
    {
        OrganizationId = conversation.OrganizationId,
        ConversationId = conversation.Id,
        Direction = MessageDirection.Inbound,
        SenderType = MessageSender.Customer,
        ExternalId = externalId,
        Text = Truncate(text),
        Attachments = [.. attachments],
        DeliveryStatus = DeliveryStatus.Received,
        SentAt = sentAt,
        CreatedAt = now,
    };

    /// <summary>A message the business sent outside our app (echo), recorded so the thread is complete.</summary>
    public static Message Echo(Conversation conversation, string externalId, string? text,
        IEnumerable<MessageAttachment> attachments, DateTimeOffset sentAt, DateTimeOffset now) => new()
    {
        OrganizationId = conversation.OrganizationId,
        ConversationId = conversation.Id,
        Direction = MessageDirection.Outbound,
        SenderType = MessageSender.Page,
        ExternalId = externalId,
        Text = Truncate(text),
        Attachments = [.. attachments],
        DeliveryStatus = DeliveryStatus.Sent,
        SentAt = sentAt,
        CreatedAt = now,
    };

    public static Message AgentReply(Conversation conversation, Guid memberId, string text, string idempotencyKey,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > OutboundTextMaxLength)
        {
            throw new DomainException("A reply needs 1–2000 characters.");
        }

        return new Message
        {
            OrganizationId = conversation.OrganizationId,
            ConversationId = conversation.Id,
            Direction = MessageDirection.Outbound,
            SenderType = MessageSender.Agent,
            SenderMemberId = memberId,
            Text = text,
            DeliveryStatus = DeliveryStatus.Queued,
            IdempotencyKey = idempotencyKey,
            SentAt = now,
            CreatedAt = now,
        };
    }

    /// <summary>A reply written by the AI (after safety and output checks), or a fixed safety message.</summary>
    public static Message AiReply(Conversation conversation, string text, string idempotencyKey, Guid? aiRunId,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > OutboundTextMaxLength)
        {
            throw new DomainException("A reply needs 1–2000 characters.");
        }

        return new Message
        {
            OrganizationId = conversation.OrganizationId,
            ConversationId = conversation.Id,
            Direction = MessageDirection.Outbound,
            SenderType = MessageSender.Ai,
            Text = text,
            DeliveryStatus = DeliveryStatus.Queued,
            IdempotencyKey = idempotencyKey,
            AiRunId = aiRunId,
            SentAt = now,
            CreatedAt = now,
        };
    }

    public void LinkAiRun(Guid aiRunId) => AiRunId = aiRunId;

    public void MarkSent(string externalId)
    {
        ExternalId = externalId;
        DeliveryStatus = DeliveryStatus.Sent;
        ErrorCode = null;
    }

    public void MarkFailed(string errorCode)
    {
        DeliveryStatus = DeliveryStatus.Failed;
        ErrorCode = errorCode;
    }

    public string? Preview => Text is null ? null : Text.Length <= 120 ? Text : Text[..120];

    private static string? Truncate(string? text) => text is { Length: > TextMaxLength } ? text[..TextMaxLength] : text;
}
