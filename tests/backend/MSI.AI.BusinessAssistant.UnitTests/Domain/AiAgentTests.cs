using MSI.AI.BusinessAssistant.Domain.AiAgents;
using MSI.AI.BusinessAssistant.Domain.Common;

namespace MSI.AI.BusinessAssistant.UnitTests.Domain;

public sealed class AiAgentTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 6, 0, 0, TimeSpan.Zero);

    private static AiAgentSettings Settings(
        string name = "Smile Assistant",
        IReadOnlyList<string>? keywords = null,
        IReadOnlyList<BusinessHoursWindow>? hours = null,
        string? instructions = null) =>
        new(name, true, AiTone.Friendly, AiLanguageMode.Auto, instructions, null, "Chamber: Dhanmondi 27", keywords, hours,
            OutsideHoursBehavior.ReplyAndInformClosed, AiModelTier.Standard, BookingMode.Instant);

    [Fact]
    public void New_agent_is_switched_off_until_the_owner_turns_it_on()
    {
        var agent = AiAgent.CreateDefault(Guid.NewGuid(), Now);

        Assert.False(agent.IsEnabled);
        Assert.Equal(BookingMode.Instant, agent.BookingMode);
        Assert.Equal(AiModelTier.Standard, agent.ModelTier);
    }

    [Fact]
    public void Update_trims_text_and_removes_duplicate_keywords()
    {
        var agent = AiAgent.CreateDefault(Guid.NewGuid(), Now);

        agent.Update(Settings(name: "  Smile Assistant ", keywords: ["ডাক্তার", "Doctor", "doctor", " "], instructions: "   "), Now);

        Assert.Equal("Smile Assistant", agent.Name);
        Assert.Equal(["ডাক্তার", "Doctor"], agent.HandoffKeywords);
        Assert.Null(agent.CustomInstructions);
        Assert.True(agent.IsEnabled);
    }

    [Fact]
    public void Update_rejects_bad_values()
    {
        var agent = AiAgent.CreateDefault(Guid.NewGuid(), Now);

        Assert.Throws<DomainException>(() => agent.Update(Settings(name: " "), Now));
        Assert.Throws<DomainException>(() => agent.Update(Settings(instructions: new string('x', 2001)), Now));
        Assert.Throws<DomainException>(() => agent.Update(Settings(hours: [new(1, new(18, 0), new(10, 0))]), Now));
        Assert.Throws<DomainException>(() => agent.Update(Settings(hours: [new(1, new(10, 0), new(14, 0)), new(1, new(13, 0), new(20, 0))]), Now));
        Assert.Throws<DomainException>(() => agent.Update(Settings(hours: [new(7, new(10, 0), new(14, 0))]), Now));
    }

    [Fact]
    public void Business_hours_decide_whether_the_clinic_is_open()
    {
        var agent = AiAgent.CreateDefault(Guid.NewGuid(), Now);
        Assert.True(agent.IsOpenAt(new DateTime(2026, 11, 27, 3, 0, 0))); // no hours = always open

        // Saturday 17:00–21:00 only
        agent.Update(Settings(hours: [new(6, new(17, 0), new(21, 0))]), Now);

        Assert.True(agent.IsOpenAt(new DateTime(2026, 11, 28, 17, 0, 0)));   // Saturday 17:00
        Assert.False(agent.IsOpenAt(new DateTime(2026, 11, 28, 21, 0, 0)));  // end is exclusive
        Assert.False(agent.IsOpenAt(new DateTime(2026, 11, 29, 18, 0, 0)));  // Sunday
    }

    [Fact]
    public void Cost_estimate_uses_separate_prices_for_cached_input()
    {
        var price = new AiModelPrice(InputPerMillion: 0.10m, CachedInputPerMillion: 0.01m, OutputPerMillion: 0.50m);

        var cost = price.Estimate(new AiTokenUsage(InputTokens: 4_000, CachedInputTokens: 10_000, OutputTokens: 300));

        Assert.Equal(0.00065m, cost); // 0.0004 + 0.0001 + 0.00015
        Assert.Equal(0m, price.Estimate(AiTokenUsage.None));
    }

    [Fact]
    public void Token_usage_adds_up_across_model_calls() =>
        Assert.Equal(new AiTokenUsage(3, 5, 7), new AiTokenUsage(1, 2, 3).Add(new AiTokenUsage(2, 3, 4)));

    [Fact]
    public void Usage_month_is_the_first_day_of_the_utc_month()
    {
        // 1 Dec 03:00 in Dhaka (UTC+6) is still 30 Nov in UTC, so it counts for November.
        Assert.Equal(new DateOnly(2026, 11, 1), AiUsageMonthly.MonthOf(new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.FromHours(6))));
        Assert.Equal(new DateOnly(2026, 12, 1), AiUsageMonthly.MonthOf(new DateTimeOffset(2026, 12, 1, 7, 0, 0, TimeSpan.FromHours(6))));
    }

    [Fact]
    public void Ai_run_rejects_negative_numbers() =>
        Assert.Throws<DomainException>(() => AiRun.Record(Guid.NewGuid(), null, null, false, "anthropic", "m",
            AiTokenUsage.None, -1m, 0, 0, AiRunOutcome.Replied, null, Now));
}
