using System.Collections.Concurrent;
using MSI.AI.BusinessAssistant.Application.Abstractions;

namespace MSI.AI.BusinessAssistant.IntegrationTests;

/// <summary>Stands in for Meta's Graph API in tests: no network, records what the app asked for.</summary>
public sealed class FakeMessengerClient : IMessengerClient
{
    public bool IsConfigured => true;

    /// <summary>Pages returned for any user token (token values are fake).</summary>
    public List<FacebookPageInfo> Pages { get; } =
    [
        new("1001", "Smile Dental Page", "page-token-1001-secret", ["MODERATE", "MANAGE"]),
        new("1002", "Second Page", "page-token-1002-secret", ["MODERATE"]),
    ];

    public ConcurrentQueue<string> Subscribed { get; } = new();

    public ConcurrentQueue<(string PageId, string Token, string Psid, string Text)> Sent { get; } = new();

    public SendFailure NextSendFailure { get; set; } = SendFailure.None;

    public Task<string> ExchangeUserTokenAsync(string shortLivedUserToken, CancellationToken cancellationToken) =>
        shortLivedUserToken == "bad-token"
            ? throw new HttpRequestException("Meta Graph API error 190.")
            : Task.FromResult("long-lived-" + shortLivedUserToken);

    public Task<IReadOnlyList<FacebookPageInfo>> GetPagesAsync(string userToken, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FacebookPageInfo>>(Pages);

    public Task SubscribeAppAsync(string pageId, string pageToken, CancellationToken cancellationToken)
    {
        Subscribed.Enqueue(pageId);
        return Task.CompletedTask;
    }

    public Task UnsubscribeAppAsync(string pageId, string pageToken, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<SendResult> SendTextAsync(string pageId, string pageToken, string recipientPsid, string text, CancellationToken cancellationToken)
    {
        if (NextSendFailure != SendFailure.None)
        {
            return Task.FromResult(new SendResult(null, NextSendFailure, "graph_190"));
        }

        Sent.Enqueue((pageId, pageToken, recipientPsid, text));
        return Task.FromResult(new SendResult($"m_sent_{Guid.NewGuid():N}", SendFailure.None, null));
    }

    /// <summary>"psid-timeout" simulates Graph timing out (HttpClient throws TaskCanceledException).</summary>
    public Task<string?> GetUserNameAsync(string psid, string pageToken, CancellationToken cancellationToken) =>
        psid == "psid-timeout"
            ? throw new TaskCanceledException("Graph timed out")
            : Task.FromResult<string?>($"Patient {psid}");
}
