using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Application.Features.Healthcare;
using MSI.AI.BusinessAssistant.Domain.AiAgents;

namespace MSI.AI.BusinessAssistant.Application.Features.AiAgents;

/// <summary>Wire format: enums as snake_case text, times as "HH:mm".</summary>
public sealed record BusinessHoursDto(int Weekday, string Start, string End);

public sealed record AiAgentDto(
    string Name, bool IsEnabled, string Tone, string LanguageMode, string? CustomInstructions, string? GreetingMessage,
    string? ClinicInfo, IReadOnlyList<string> HandoffKeywords, IReadOnlyList<BusinessHoursDto> BusinessHours,
    string OutsideHoursBehavior, string ModelTier, string BookingMode, bool AiAvailable, DateTimeOffset? UpdatedAt);

public sealed record UpdateAiAgentRequest(
    string Name, bool IsEnabled, string Tone, string LanguageMode, string? CustomInstructions, string? GreetingMessage,
    string? ClinicInfo, IReadOnlyList<string>? HandoffKeywords, IReadOnlyList<BusinessHoursDto>? BusinessHours,
    string OutsideHoursBehavior, string ModelTier, string BookingMode);

public sealed record AiUsageDto(string Month, int Replies, int ReplyLimit, int TestMessages, int TestLimit, decimal EstimatedCostUsd);

public sealed class UpdateAiAgentRequestValidator : AbstractValidator<UpdateAiAgentRequest>
{
    public UpdateAiAgentRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(AiAgent.MaxNameLength);
        RuleFor(x => x.Tone).Must(Valid<AiTone>).WithMessage("Unknown tone.");
        RuleFor(x => x.LanguageMode).Must(Valid<AiLanguageMode>).WithMessage("Unknown language mode.");
        RuleFor(x => x.OutsideHoursBehavior).Must(Valid<OutsideHoursBehavior>).WithMessage("Unknown outside-hours behaviour.");
        RuleFor(x => x.ModelTier).Must(Valid<AiModelTier>).WithMessage("Unknown model tier.");
        RuleFor(x => x.BookingMode).Must(Valid<BookingMode>).WithMessage("Unknown booking mode.");
        RuleFor(x => x.CustomInstructions).MaximumLength(AiAgent.MaxInstructionsLength);
        RuleFor(x => x.GreetingMessage).MaximumLength(AiAgent.MaxGreetingLength);
        RuleFor(x => x.ClinicInfo).MaximumLength(AiAgent.MaxClinicInfoLength);
        RuleFor(x => x.HandoffKeywords).Must(k => k is null || k.Count <= AiAgent.MaxHandoffKeywords)
            .WithMessage($"At most {AiAgent.MaxHandoffKeywords} keywords.");
        RuleForEach(x => x.HandoffKeywords).NotEmpty().MaximumLength(AiAgent.MaxKeywordLength);
        RuleFor(x => x.BusinessHours).Must(h => h is null || h.Count <= 21).WithMessage("At most 21 time windows.");
        RuleForEach(x => x.BusinessHours).ChildRules(w =>
        {
            w.RuleFor(h => h.Weekday).InclusiveBetween(0, 6);
            w.RuleFor(h => h.Start).Must(t => AgentMapping.ParseTime(t) is not null).WithMessage("Use HH:mm.");
            w.RuleFor(h => h.End).Must(t => AgentMapping.ParseTime(t) is not null).WithMessage("Use HH:mm.");
            w.RuleFor(h => h).Must(h => AgentMapping.ParseTime(h.Start) < AgentMapping.ParseTime(h.End))
                .WithMessage("Start must be before end.").WithName("End");
        });
    }

    private static bool Valid<TEnum>(string value) where TEnum : struct, Enum => HealthcareText.Parse<TEnum>(value) is not null;
}

internal static class AgentMapping
{
    public static TimeOnly? ParseTime(string? value) =>
        TimeOnly.TryParseExact(value, "HH:mm", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var t) ? t : null;

    public static AiAgentDto ToDto(AiAgent a, bool aiAvailable, bool saved) => new(
        a.Name, a.IsEnabled, HealthcareText.Snake(a.Tone), HealthcareText.Snake(a.LanguageMode), a.CustomInstructions,
        a.GreetingMessage, a.ClinicInfo, a.HandoffKeywords,
        [.. a.BusinessHours.Select(h => new BusinessHoursDto(h.Weekday, h.Start.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            h.End.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)))],
        HealthcareText.Snake(a.OutsideHoursBehavior), HealthcareText.Snake(a.ModelTier), HealthcareText.Snake(a.BookingMode),
        aiAvailable, saved ? a.UpdatedAt : null);
}

/// <summary>
/// The business's AI assistant settings and its monthly usage. Settings are created lazily: until an admin saves
/// them, GET returns safe defaults (AI switched off).
/// </summary>
public sealed class AiAgentHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    IAiConfiguration ai,
    AuditTrail audit,
    TimeProvider clock)
{
    public async Task<Result<AiAgentDto>> GetAsync(CancellationToken ct)
    {
        var orgId = tenant.OrganizationId ?? throw new InvalidOperationException("Tenant is not set.");
        var agent = await db.AiAgents.AsNoTracking().SingleOrDefaultAsync(ct);
        return AgentMapping.ToDto(agent ?? AiAgent.CreateDefault(orgId, clock.GetUtcNow()), ai.IsConfigured, agent is not null);
    }

    public async Task<Result<AiAgentDto>> UpdateAsync(UpdateAiAgentRequest r, CancellationToken ct)
    {
        var orgId = tenant.OrganizationId ?? throw new InvalidOperationException("Tenant is not set.");
        var now = clock.GetUtcNow();
        var agent = await db.AiAgents.SingleOrDefaultAsync(ct);
        var isNew = agent is null;
        agent ??= AiAgent.CreateDefault(orgId, now);
        var wasEnabled = !isNew && agent.IsEnabled;

        agent.Update(new AiAgentSettings(
            r.Name,
            r.IsEnabled,
            HealthcareText.Parse<AiTone>(r.Tone)!.Value,
            HealthcareText.Parse<AiLanguageMode>(r.LanguageMode)!.Value,
            r.CustomInstructions,
            r.GreetingMessage,
            r.ClinicInfo,
            r.HandoffKeywords,
            [.. (r.BusinessHours ?? []).Select(h => new BusinessHoursWindow(h.Weekday, AgentMapping.ParseTime(h.Start)!.Value, AgentMapping.ParseTime(h.End)!.Value))],
            HealthcareText.Parse<OutsideHoursBehavior>(r.OutsideHoursBehavior)!.Value,
            HealthcareText.Parse<AiModelTier>(r.ModelTier)!.Value,
            HealthcareText.Parse<BookingMode>(r.BookingMode)!.Value), now);

        if (isNew)
        {
            db.AiAgents.Add(agent);
        }

        // Audit what changed in kind, not the owner's free text (it may contain personal or business details).
        audit.Record(wasEnabled == agent.IsEnabled ? "ai_agent.updated" : agent.IsEnabled ? "ai_agent.enabled" : "ai_agent.disabled",
            orgId, "ai_agent", agent.Id, new { agent.IsEnabled, tier = r.ModelTier, bookingMode = r.BookingMode });
        await db.SaveChangesAsync(ct);
        return AgentMapping.ToDto(agent, ai.IsConfigured, saved: true);
    }

    public async Task<Result<AiUsageDto>> UsageAsync(CancellationToken ct)
    {
        var month = AiUsageMonthly.MonthOf(clock.GetUtcNow());
        var row = await db.AiUsageMonthly.AsNoTracking().SingleOrDefaultAsync(u => u.Month == month, ct);
        return new AiUsageDto(month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
            row?.Replies ?? 0, ai.MonthlyReplyLimit, row?.TestMessages ?? 0, ai.MonthlyTestLimit, row?.CostUsd ?? 0m);
    }
}
