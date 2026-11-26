using Microsoft.Extensions.AI;
using MSI.AI.BusinessAssistant.Domain.AiAgents;

namespace MSI.AI.BusinessAssistant.Application.Abstractions;

/// <summary>Server-side AI configuration (provider, models per tier, prices, limits). Never stored per tenant.</summary>
public interface IAiConfiguration
{
    /// <summary>False until an API key is configured; the AI then stays silent and the inbox works as before.</summary>
    bool IsConfigured { get; }

    string Provider { get; }

    string ModelFor(AiModelTier tier);

    /// <summary>Price of a model, or null when unknown (cost is then recorded as 0 and logged as a config gap).</summary>
    AiModelPrice? PriceFor(string model);

    /// <summary>Monthly AI reply limit until plans exist (Phase 10 replaces this with the plan's limit).</summary>
    int MonthlyReplyLimit { get; }

    /// <summary>Monthly limit for the owner's "try the AI" console, so testing cannot run up an unlimited bill.</summary>
    int MonthlyTestLimit { get; }

    /// <summary>How long to wait after a customer message before replying (more messages push it later).</summary>
    TimeSpan ReplyDebounce { get; }
}

/// <summary>Creates the chat client for a tier. The rest of the app only sees Microsoft.Extensions.AI's IChatClient.</summary>
public interface IAiChatClientFactory
{
    IChatClient Create(AiModelTier tier);
}

/// <summary>
/// Atomic monthly counters (one SQL statement each, like the serial allocator): concurrent replies can never push
/// a business past its limit.
/// </summary>
public interface IAiUsageCounter
{
    /// <summary>Counts one AI reply if the business is under <paramref name="limit"/>; returns the new count or null when the limit is reached.</summary>
    Task<int?> TryConsumeReplyAsync(DateOnly month, int limit, CancellationToken cancellationToken);

    /// <summary>Same for test-console messages.</summary>
    Task<int?> TryConsumeTestAsync(DateOnly month, int limit, CancellationToken cancellationToken);

    /// <summary>Adds the estimated cost of a finished run to the month.</summary>
    Task AddCostAsync(DateOnly month, decimal costUsd, CancellationToken cancellationToken);
}
