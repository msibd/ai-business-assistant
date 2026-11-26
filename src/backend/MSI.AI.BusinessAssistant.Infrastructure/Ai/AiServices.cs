using Anthropic;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.AiAgents;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.Infrastructure.Ai;

/// <summary>
/// Section "AI". The API key comes from user-secrets (dev) or an environment variable (production:
/// <c>AI__Anthropic__ApiKey</c>), never from appsettings in the repository. Prices are configuration so they can be
/// updated without a release; models per tier too (D9 is decided by the evaluation).
/// </summary>
public sealed class AiOptions
{
    public const string SectionName = "AI";

    public string Provider { get; set; } = "anthropic";
    public AnthropicSettings Anthropic { get; set; } = new();
    public string StandardModel { get; set; } = "claude-haiku-5-5";
    public string AdvancedModel { get; set; } = "claude-sonnet-5-5";
    public int MaxOutputTokens { get; set; } = 1024;
    public int MonthlyReplyLimit { get; set; } = 200;
    public int MonthlyTestLimit { get; set; } = 100;
    public double ReplyDebounceSeconds { get; set; } = 6;

    /// <summary>US$ per million tokens, keyed by model id.</summary>
    public Dictionary<string, ModelPrice> Prices { get; set; } = new(StringComparer.Ordinal);

    public sealed class AnthropicSettings
    {
        public string? ApiKey { get; set; }
    }

    public sealed class ModelPrice
    {
        public decimal Input { get; set; }
        public decimal CachedInput { get; set; }
        public decimal Output { get; set; }
    }
}

internal sealed class AiConfiguration(IOptions<AiOptions> options) : IAiConfiguration
{
    private readonly AiOptions o = options.Value;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(o.Anthropic.ApiKey);

    public string Provider => o.Provider;

    public string ModelFor(AiModelTier tier) => tier == AiModelTier.Advanced ? o.AdvancedModel : o.StandardModel;

    public AiModelPrice? PriceFor(string model) =>
        o.Prices.TryGetValue(model, out var p) ? new AiModelPrice(p.Input, p.CachedInput, p.Output) : null;

    public int MonthlyReplyLimit => o.MonthlyReplyLimit;

    public int MonthlyTestLimit => o.MonthlyTestLimit;

    public TimeSpan ReplyDebounce => TimeSpan.FromSeconds(Math.Clamp(o.ReplyDebounceSeconds, 0, 60));
}

/// <summary>
/// One Anthropic HTTP client for the process (it is thread-safe and pools connections); an <see cref="IChatClient"/>
/// view per tier on top of it.
/// </summary>
internal sealed class AnthropicChatClientFactory(IOptions<AiOptions> options) : IAiChatClientFactory, IDisposable
{
    private readonly Lazy<AnthropicClient> client = new(() =>
    {
        var key = options.Value.Anthropic.ApiKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException("AI is not configured (AI:Anthropic:ApiKey is empty).");
        }

        return new AnthropicClient { ApiKey = key };
    });

    public IChatClient Create(AiModelTier tier)
    {
        var o = options.Value;
        var model = tier == AiModelTier.Advanced ? o.AdvancedModel : o.StandardModel;
        return WithTools(client.Value.AsIChatClient(model, o.MaxOutputTokens));
    }

    /// <summary>
    /// Runs tool calls automatically, one at a time (tools share the request's DbContext, which is not thread-safe),
    /// at most 5 rounds per reply so a confused model cannot loop and spend money.
    /// </summary>
    public static IChatClient WithTools(IChatClient inner) =>
        new ChatClientBuilder(inner)
            .UseFunctionInvocation(configure: f =>
            {
                f.AllowConcurrentInvocation = false;
                f.MaximumIterationsPerRequest = 5;
            })
            .Build();

    public void Dispose()
    {
        if (client.IsValueCreated)
        {
            client.Value.Dispose();
        }
    }
}

/// <summary>
/// Monthly AI counters as single upsert statements: the conditional DO UPDATE makes "check the limit and count"
/// one atomic step, so concurrent replies cannot pass the limit. Runs in the current tenant only.
/// </summary>
internal sealed class AiUsageCounter(AppDbContext db, ITenantContext tenant, TimeProvider clock) : IAiUsageCounter
{
    public Task<int?> TryConsumeReplyAsync(DateOnly month, int limit, CancellationToken cancellationToken) =>
        ConsumeAsync(month, limit, test: false, cancellationToken);

    public Task<int?> TryConsumeTestAsync(DateOnly month, int limit, CancellationToken cancellationToken) =>
        ConsumeAsync(month, limit, test: true, cancellationToken);

    public async Task AddCostAsync(DateOnly month, decimal costUsd, CancellationToken cancellationToken)
    {
        var org = Org();
        var now = clock.GetUtcNow();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO ai_usage_monthly (id, organization_id, month, replies, test_messages, cost_usd, created_at, updated_at)
            VALUES ({Guid.CreateVersion7()}, {org}, {month}, 0, 0, {costUsd}, {now}, {now})
            ON CONFLICT (organization_id, month)
            DO UPDATE SET cost_usd = ai_usage_monthly.cost_usd + EXCLUDED.cost_usd, updated_at = EXCLUDED.updated_at
            """, cancellationToken);
    }

    private async Task<int?> ConsumeAsync(DateOnly month, int limit, bool test, CancellationToken ct)
    {
        if (limit <= 0)
        {
            return null;
        }

        var org = Org();
        var now = clock.GetUtcNow();
        // Two statements instead of a dynamic column name: SQL text stays constant and fully parameterized.
        var rows = test
            ? await db.Database.SqlQuery<int>($"""
                INSERT INTO ai_usage_monthly (id, organization_id, month, replies, test_messages, cost_usd, created_at, updated_at)
                VALUES ({Guid.CreateVersion7()}, {org}, {month}, 0, 1, 0, {now}, {now})
                ON CONFLICT (organization_id, month)
                DO UPDATE SET test_messages = ai_usage_monthly.test_messages + 1, updated_at = EXCLUDED.updated_at
                WHERE ai_usage_monthly.test_messages < {limit}
                RETURNING test_messages AS "Value"
                """).ToListAsync(ct)
            : await db.Database.SqlQuery<int>($"""
                INSERT INTO ai_usage_monthly (id, organization_id, month, replies, test_messages, cost_usd, created_at, updated_at)
                VALUES ({Guid.CreateVersion7()}, {org}, {month}, 1, 0, 0, {now}, {now})
                ON CONFLICT (organization_id, month)
                DO UPDATE SET replies = ai_usage_monthly.replies + 1, updated_at = EXCLUDED.updated_at
                WHERE ai_usage_monthly.replies < {limit}
                RETURNING replies AS "Value"
                """).ToListAsync(ct);
        return rows.Count == 1 ? rows[0] : null;
    }

    private Guid Org() => tenant.OrganizationId ?? throw new InvalidOperationException("Tenant is not set.");
}
