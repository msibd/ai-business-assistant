using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.AiAgents;

namespace MSI.AI.BusinessAssistant.Application.Features.AiAgents;

/// <summary>What the reply engine needs to know about one finished AI attempt.</summary>
public sealed record AiRunResult(
    Guid? ConversationId,
    Guid? TriggerMessageId,
    bool IsTest,
    string Model,
    AiTokenUsage Usage,
    int LatencyMs,
    int ToolCalls,
    AiRunOutcome Outcome,
    string? ErrorCode);

/// <summary>
/// Usage limits and cost recording for AI replies (PRD M13). The reply engine asks <see cref="TryStartReplyAsync"/>
/// before calling the model (the slot is taken atomically, so parallel replies cannot overshoot the limit) and calls
/// <see cref="RecordAsync"/> afterwards. When the limit is reached the AI stops; the inbox keeps working.
/// </summary>
public sealed class AiUsageService(
    IAppDbContext db,
    ITenantContext tenant,
    IAiConfiguration ai,
    IAiUsageCounter counter,
    TimeProvider clock)
{
    /// <summary>Takes one reply (or test) slot for this month. False = monthly limit reached.</summary>
    public async Task<bool> TryStartAsync(bool isTest, CancellationToken ct)
    {
        var month = AiUsageMonthly.MonthOf(clock.GetUtcNow());
        var count = isTest
            ? await counter.TryConsumeTestAsync(month, ai.MonthlyTestLimit, ct)
            : await counter.TryConsumeReplyAsync(month, ai.MonthlyReplyLimit, ct);
        return count is not null;
    }

    public Task<bool> TryStartReplyAsync(CancellationToken ct) => TryStartAsync(isTest: false, ct);

    /// <summary>Stores the run (no message text) and adds its estimated cost to the month. Returns the run.</summary>
    public async Task<AiRun> RecordAsync(AiRunResult r, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(r);
        var orgId = tenant.OrganizationId ?? throw new InvalidOperationException("Tenant is not set.");
        var now = clock.GetUtcNow();
        var cost = ai.PriceFor(r.Model)?.Estimate(r.Usage) ?? 0m;
        var run = AiRun.Record(orgId, r.ConversationId, r.TriggerMessageId, r.IsTest, ai.Provider, r.Model, r.Usage,
            cost, r.LatencyMs, r.ToolCalls, r.Outcome, r.ErrorCode, now);
        db.AiRuns.Add(run);
        await db.SaveChangesAsync(ct);
        if (cost > 0)
        {
            await counter.AddCostAsync(AiUsageMonthly.MonthOf(now), cost, ct);
        }

        return run;
    }
}
