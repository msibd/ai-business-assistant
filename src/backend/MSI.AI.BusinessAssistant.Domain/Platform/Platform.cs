using MSI.AI.BusinessAssistant.Domain.Common;

namespace MSI.AI.BusinessAssistant.Domain.Platform;

public enum WebhookEventStatus
{
    Pending,
    Done,
    Ignored,
    Failed,
}

/// <summary>
/// One provider event (e.g. one Messenger message) stored before processing. The unique
/// (provider, event_key) index makes Meta's retries harmless. Payload holds personal data and is
/// removed by retention after 30 days. Not tenant-owned: the tenant is resolved during processing.
/// </summary>
public sealed class InboundWebhookEvent : Entity
{
    private InboundWebhookEvent()
    {
    }

    public string Provider { get; private set; } = string.Empty;
    public string EventKey { get; private set; } = string.Empty;
    public string ExternalAccountId { get; private set; } = string.Empty;
    public Guid? OrganizationId { get; private set; }
    public string Payload { get; private set; } = "{}";
    public WebhookEventStatus Status { get; private set; } = WebhookEventStatus.Pending;
    public short Attempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }

    public static InboundWebhookEvent Receive(string provider, string eventKey, string externalAccountId, string payloadJson,
        DateTimeOffset now) => new()
    {
        Provider = provider,
        EventKey = eventKey,
        ExternalAccountId = externalAccountId,
        Payload = payloadJson,
        CreatedAt = now,
    };

    public void Processed(Guid organizationId, DateTimeOffset now)
    {
        OrganizationId = organizationId;
        Status = WebhookEventStatus.Done;
        ProcessedAt = now;
        LastError = null;
    }

    public void Ignore(string reason, DateTimeOffset now)
    {
        Status = WebhookEventStatus.Ignored;
        LastError = reason;
        ProcessedAt = now;
    }

    public void AttemptFailed(string error)
    {
        Attempts++;
        LastError = error.Length > 500 ? error[..500] : error;
        Status = WebhookEventStatus.Failed;
    }
}

public enum JobStatus
{
    Pending,
    Running,
    Succeeded,
    Dead,
}

/// <summary>
/// A unit of background work in PostgreSQL (DATABASE.md §5.8). Workers claim jobs with
/// FOR UPDATE SKIP LOCKED; failed jobs retry with backoff until max attempts. Payload carries ids only.
/// </summary>
public sealed class Job : Entity
{
    private Job()
    {
    }

    public Guid? OrganizationId { get; private set; }
    public string Type { get; private set; } = string.Empty;
    public string Payload { get; private set; } = "{}";
    public JobStatus Status { get; private set; } = JobStatus.Pending;
    public DateTimeOffset RunAfter { get; private set; }
    public short Attempts { get; private set; }
    public short MaxAttempts { get; private set; } = 5;
    public string? DedupeKey { get; private set; }
    public string? LockedBy { get; private set; }
    public DateTimeOffset? LockedUntil { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    public static Job Enqueue(string type, string payloadJson, DateTimeOffset now, Guid? organizationId = null,
        string? dedupeKey = null, DateTimeOffset? runAfter = null) => new()
    {
        Type = type,
        Payload = payloadJson,
        OrganizationId = organizationId,
        DedupeKey = dedupeKey,
        RunAfter = runAfter ?? now,
        CreatedAt = now,
    };

    /// <summary>Debounce: a pending job runs later (e.g. the customer is still typing several short messages).</summary>
    public void Postpone(DateTimeOffset runAfter)
    {
        if (Status == JobStatus.Pending && runAfter > RunAfter)
        {
            RunAfter = runAfter;
        }
    }

    public void Succeeded(DateTimeOffset now)
    {
        Status = JobStatus.Succeeded;
        CompletedAt = now;
        LockedBy = null;
        LockedUntil = null;
    }

    /// <summary>Retries with exponential backoff (10 s, 20 s, 40 s, …) until MaxAttempts, then Dead.</summary>
    public void Failed(string error, DateTimeOffset now)
    {
        LastError = error.Length > 1000 ? error[..1000] : error;
        LockedBy = null;
        LockedUntil = null;
        if (Attempts >= MaxAttempts)
        {
            Status = JobStatus.Dead;
            CompletedAt = now;
            return;
        }

        Status = JobStatus.Pending;
        RunAfter = now + TimeSpan.FromSeconds(10 * Math.Pow(2, Attempts - 1));
    }
}
