using MSI.AI.BusinessAssistant.Domain.Common;

namespace MSI.AI.BusinessAssistant.Domain.AiAgents;

public enum AiTone
{
    Friendly,
    Formal,
}

/// <summary>Reply language: mirror the customer (Bangla / Banglish / English) or always one language.</summary>
public enum AiLanguageMode
{
    Auto,
    Bn,
    En,
}

public enum OutsideHoursBehavior
{
    ReplyNormally,
    ReplyAndInformClosed,
    HandoffOnly,
}

/// <summary>Which model class answers. Concrete model names live in server configuration, never in the database.</summary>
public enum AiModelTier
{
    Standard,
    Advanced,
}

/// <summary>D20: the AI books a serial directly (capacity is enforced by the database) or only records a request.</summary>
public enum BookingMode
{
    Instant,
    Request,
}

/// <summary>An opening window on one weekday (0 = Sunday … 6 = Saturday), local clinic time.</summary>
public sealed record BusinessHoursWindow(int Weekday, TimeOnly Start, TimeOnly End);

/// <summary>
/// The business's AI assistant settings (one per organization for now; DATABASE §5.6 allows several agents later).
/// Custom instructions and clinic info are owner-written text: the reply engine places them *below* the platform
/// safety rules and treats clinic info as data, so they can shape tone and content but never override safety.
/// </summary>
public sealed class AiAgent : Entity, ITenantOwned
{
    public const int MaxNameLength = 60;
    public const int MaxInstructionsLength = 2000;
    public const int MaxGreetingLength = 500;
    public const int MaxClinicInfoLength = 4000;
    public const int MaxHandoffKeywords = 30;
    public const int MaxKeywordLength = 60;

    private AiAgent()
    {
    }

    public Guid OrganizationId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public bool IsEnabled { get; private set; }
    public AiTone Tone { get; private set; }
    public AiLanguageMode LanguageMode { get; private set; }
    public string? CustomInstructions { get; private set; }
    public string? GreetingMessage { get; private set; }
    public string? ClinicInfo { get; private set; }
    public List<string> HandoffKeywords { get; private set; } = [];
    public List<BusinessHoursWindow> BusinessHours { get; private set; } = [];
    public OutsideHoursBehavior OutsideHoursBehavior { get; private set; }
    public AiModelTier ModelTier { get; private set; }
    public BookingMode BookingMode { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Safe defaults: switched off until the owner reviews the settings and turns the AI on.</summary>
    public static AiAgent CreateDefault(Guid organizationId, DateTimeOffset now) => new()
    {
        OrganizationId = organizationId,
        Name = "Assistant",
        IsEnabled = false,
        Tone = AiTone.Friendly,
        LanguageMode = AiLanguageMode.Auto,
        OutsideHoursBehavior = OutsideHoursBehavior.ReplyNormally,
        ModelTier = AiModelTier.Standard,
        BookingMode = BookingMode.Instant,
        CreatedAt = now,
        UpdatedAt = now,
    };

    public void Update(AiAgentSettings s, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(s);
        var name = s.Name.Trim();
        if (name.Length is 0 or > MaxNameLength)
        {
            throw new DomainException("Agent name must be 1–60 characters.");
        }

        Name = name;
        IsEnabled = s.IsEnabled;
        Tone = s.Tone;
        LanguageMode = s.LanguageMode;
        CustomInstructions = Limit(s.CustomInstructions, MaxInstructionsLength);
        GreetingMessage = Limit(s.GreetingMessage, MaxGreetingLength);
        ClinicInfo = Limit(s.ClinicInfo, MaxClinicInfoLength);
        HandoffKeywords = NormalizeKeywords(s.HandoffKeywords);
        BusinessHours = NormalizeHours(s.BusinessHours);
        OutsideHoursBehavior = s.OutsideHoursBehavior;
        ModelTier = s.ModelTier;
        BookingMode = s.BookingMode;
        UpdatedAt = now;
    }

    /// <summary>True when there are no hours configured (always open) or <paramref name="local"/> falls in a window.</summary>
    public bool IsOpenAt(DateTime local)
    {
        if (BusinessHours.Count == 0)
        {
            return true;
        }

        var day = (int)local.DayOfWeek;
        var time = TimeOnly.FromDateTime(local);
        return BusinessHours.Any(w => w.Weekday == day && time >= w.Start && time < w.End);
    }

    private static string? Limit(string? text, int max)
    {
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t))
        {
            return null;
        }

        return t.Length <= max ? t : throw new DomainException($"Text must be at most {max} characters.");
    }

    private static List<string> NormalizeKeywords(IEnumerable<string>? keywords)
    {
        var list = (keywords ?? [])
            .Select(k => k.Trim())
            .Where(k => k.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (list.Count > MaxHandoffKeywords || list.Any(k => k.Length > MaxKeywordLength))
        {
            throw new DomainException("Too many or too long handoff keywords.");
        }

        return list;
    }

    private static List<BusinessHoursWindow> NormalizeHours(IEnumerable<BusinessHoursWindow>? hours)
    {
        var list = (hours ?? []).OrderBy(h => h.Weekday).ThenBy(h => h.Start).ToList();
        if (list.Any(h => h.Weekday is < 0 or > 6 || h.End <= h.Start) || list.Count > 21)
        {
            throw new DomainException("Business hours must be valid windows (start before end, weekday 0–6).");
        }

        for (var i = 1; i < list.Count; i++)
        {
            if (list[i].Weekday == list[i - 1].Weekday && list[i].Start < list[i - 1].End)
            {
                throw new DomainException("Business hours on the same day must not overlap.");
            }
        }

        return list;
    }
}

/// <summary>All settable fields of an agent (input to <see cref="AiAgent.Update"/>).</summary>
public sealed record AiAgentSettings(
    string Name,
    bool IsEnabled,
    AiTone Tone,
    AiLanguageMode LanguageMode,
    string? CustomInstructions,
    string? GreetingMessage,
    string? ClinicInfo,
    IReadOnlyList<string>? HandoffKeywords,
    IReadOnlyList<BusinessHoursWindow>? BusinessHours,
    OutsideHoursBehavior OutsideHoursBehavior,
    AiModelTier ModelTier,
    BookingMode BookingMode);

public enum AiRunOutcome
{
    Replied,
    HandedOff,
    BlockedByCheck,
    Failed,
    Skipped,
}

/// <summary>
/// One AI attempt (a reply or a test-console message): which model, how many tokens, what it cost, what happened.
/// Holds no message text or personal data — only counts, codes and a short tool summary.
/// </summary>
public sealed class AiRun : Entity, ITenantOwned
{
    private AiRun()
    {
    }

    public Guid OrganizationId { get; private set; }
    public Guid? ConversationId { get; private set; }
    public Guid? TriggerMessageId { get; private set; }
    public bool IsTest { get; private set; }
    public string Provider { get; private set; } = string.Empty;
    public string Model { get; private set; } = string.Empty;
    public int InputTokens { get; private set; }
    public int CachedInputTokens { get; private set; }
    public int OutputTokens { get; private set; }
    public decimal EstimatedCostUsd { get; private set; }
    public int LatencyMs { get; private set; }
    public int ToolCallCount { get; private set; }
    public AiRunOutcome Outcome { get; private set; }
    public string? ErrorCode { get; private set; }

    public static AiRun Record(Guid organizationId, Guid? conversationId, Guid? triggerMessageId, bool isTest,
        string provider, string model, AiTokenUsage usage, decimal costUsd, int latencyMs, int toolCalls,
        AiRunOutcome outcome, string? errorCode, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(usage);
        if (costUsd < 0 || latencyMs < 0 || toolCalls < 0)
        {
            throw new DomainException("AI run numbers cannot be negative.");
        }

        return new AiRun
        {
            OrganizationId = organizationId,
            ConversationId = conversationId,
            TriggerMessageId = triggerMessageId,
            IsTest = isTest,
            Provider = provider,
            Model = model,
            InputTokens = usage.InputTokens,
            CachedInputTokens = usage.CachedInputTokens,
            OutputTokens = usage.OutputTokens,
            EstimatedCostUsd = costUsd,
            LatencyMs = latencyMs,
            ToolCallCount = toolCalls,
            Outcome = outcome,
            ErrorCode = errorCode,
            CreatedAt = now,
        };
    }
}

/// <summary>Token counts of one or more model calls.</summary>
public sealed record AiTokenUsage(int InputTokens, int CachedInputTokens, int OutputTokens)
{
    public static readonly AiTokenUsage None = new(0, 0, 0);

    public AiTokenUsage Add(AiTokenUsage other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(InputTokens + other.InputTokens, CachedInputTokens + other.CachedInputTokens, OutputTokens + other.OutputTokens);
    }
}

/// <summary>Per-model prices in US$ per million tokens (from configuration).</summary>
public sealed record AiModelPrice(decimal InputPerMillion, decimal CachedInputPerMillion, decimal OutputPerMillion)
{
    /// <summary>
    /// Estimated cost. <see cref="AiTokenUsage.InputTokens"/> counts uncached input only; cached reads are charged
    /// at the cached rate. Estimate only — the provider's invoice is the truth.
    /// </summary>
    public decimal Estimate(AiTokenUsage usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        const decimal Million = 1_000_000m;
        return decimal.Round(
            (usage.InputTokens * InputPerMillion + usage.CachedInputTokens * CachedInputPerMillion
             + usage.OutputTokens * OutputPerMillion) / Million, 6);
    }
}

/// <summary>Monthly AI counter per business (limit enforcement and the usage card).</summary>
public sealed class AiUsageMonthly : Entity, ITenantOwned
{
    private AiUsageMonthly()
    {
    }

    public Guid OrganizationId { get; private set; }

    /// <summary>First day of the month (UTC).</summary>
    public DateOnly Month { get; private set; }

    public int Replies { get; private set; }
    public int TestMessages { get; private set; }
    public decimal CostUsd { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static DateOnly MonthOf(DateTimeOffset utc) => new(utc.UtcDateTime.Year, utc.UtcDateTime.Month, 1);
}
