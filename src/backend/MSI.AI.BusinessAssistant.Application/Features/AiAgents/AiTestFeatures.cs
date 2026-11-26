using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Application.Features.Healthcare;
using MSI.AI.BusinessAssistant.Domain.AiAgents;

namespace MSI.AI.BusinessAssistant.Application.Features.AiAgents;

/// <summary>One chat line in the test console: "customer" (what the owner types as a patient) or "assistant".</summary>
public sealed record AiTestMessage(string Role, string Text);

public sealed record AiTestRequest(IReadOnlyList<AiTestMessage> Messages);

public sealed record AiTestResponse(string Reply, string? HandoffReason, string Outcome, int ToolCalls, decimal EstimatedCostUsd);

public sealed class AiTestRequestValidator : AbstractValidator<AiTestRequest>
{
    public AiTestRequestValidator()
    {
        RuleFor(x => x.Messages).NotEmpty().Must(m => m.Count <= 30).WithMessage("At most 30 messages.")
            .Must(m => m.Count > 0 && m[^1].Role == "customer").WithMessage("The last message must be from the customer.");
        RuleForEach(x => x.Messages).ChildRules(m =>
        {
            m.RuleFor(x => x.Role).Must(r => r is "customer" or "assistant").WithMessage("Role must be 'customer' or 'assistant'.");
            m.RuleFor(x => x.Text).NotEmpty().MaximumLength(2000);
        });
    }
}

/// <summary>
/// "Try the AI": the owner chats with their assistant using the real clinic data and the same engine and safety
/// checks as Messenger, but nothing is sent to anyone and tools that change data only pretend (no real booking).
/// Test runs count against a separate monthly test limit so testing cannot run up an unlimited bill.
/// </summary>
public sealed class AiTestHandler(IAppDbContext db, ITenantContext tenant, IAiConfiguration ai, AiReplyEngine engine, TimeProvider clock)
{
    public async Task<Result<AiTestResponse>> RunAsync(AiTestRequest r, CancellationToken ct)
    {
        if (!ai.IsConfigured)
        {
            return Error.Conflict("ai_not_configured", "The AI is not set up on this server yet.");
        }

        var orgId = tenant.OrganizationId ?? throw new InvalidOperationException("Tenant is not set.");
        // Test the saved settings even while the AI is still switched off (that is the point of testing first).
        var agent = await db.AiAgents.AsNoTracking().SingleOrDefaultAsync(ct) ?? AiAgent.CreateDefault(orgId, clock.GetUtcNow());
        var history = r.Messages.Select(m => new AiChatLine(m.Role == "customer", m.Text.Trim())).ToList();
        var customerText = string.Join("\n", r.Messages.Reverse().TakeWhile(m => m.Role == "customer").Reverse().Select(m => m.Text.Trim()));

        var result = await engine.RunAsync(agent, history, customerText, AiRunContext.ForTest(agent.BookingMode), null, ct);
        return new AiTestResponse(result.Reply, result.HandoffReason, HealthcareText.Snake(result.Outcome), result.ToolCalls,
            result.CostUsd);
    }
}
