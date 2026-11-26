using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MSI.AI.BusinessAssistant.Application.Abstractions;

namespace MSI.AI.BusinessAssistant.Infrastructure.Meta;

public sealed class MetaOptions
{
    public const string SectionName = "Meta";

    public string AppId { get; set; } = string.Empty;

    /// <summary>Secret: from environment only. Used for webhook signatures and token exchange.</summary>
    public string AppSecret { get; set; } = string.Empty;

    /// <summary>The string typed into the Meta dashboard's "Verify Token" field.</summary>
    public string VerifyToken { get; set; } = string.Empty;

    /// <summary>Pin a version listed on developers.facebook.com/docs/graph-api/changelog/versions; check on each deploy.</summary>
    public string GraphApiVersion { get; set; } = "v26.0";

    public string GraphBaseUrl { get; set; } = "https://graph.facebook.com";

    public bool IsConfigured => AppId.Length > 0 && AppSecret.Length > 0;
}

/// <summary>
/// Meta Graph API over HTTP. Tokens go in the query string as Meta documents, so request URLs are never logged
/// (HttpClient logging is turned down for this client in appsettings).
/// </summary>
internal sealed class MetaGraphClient(HttpClient http, IOptions<MetaOptions> options) : IMessengerClient
{
    private MetaOptions O => options.Value;

    public bool IsConfigured => O.IsConfigured;

    private string Url(string path, params (string Key, string Value)[] query) =>
        $"{O.GraphBaseUrl.TrimEnd('/')}/{O.GraphApiVersion}/{path}?" +
        string.Join('&', query.Select(q => $"{q.Key}={Uri.EscapeDataString(q.Value)}"));

    public async Task<string> ExchangeUserTokenAsync(string shortLivedUserToken, CancellationToken cancellationToken)
    {
        EnsureConfigured();
        var json = await GetJsonAsync(Url("oauth/access_token", ("grant_type", "fb_exchange_token"), ("client_id", O.AppId),
            ("client_secret", O.AppSecret), ("fb_exchange_token", shortLivedUserToken)), cancellationToken);
        return json.GetProperty("access_token").GetString() ?? throw new HttpRequestException("No access token returned.");
    }

    /// <summary>
    /// The Pages the user granted. First the classic <c>me/accounts</c>; when that is empty — common with Facebook
    /// Login for Business, where the person picks specific Pages (often Pages managed through a Business portfolio) —
    /// the granted Page ids are read from the token's granular scopes and each Page is fetched directly.
    /// </summary>
    public async Task<IReadOnlyList<FacebookPageInfo>> GetPagesAsync(string userToken, CancellationToken cancellationToken)
    {
        EnsureConfigured();
        var json = await GetJsonAsync(Url("me/accounts", ("fields", PageFields), ("limit", "100"),
            ("access_token", userToken)), cancellationToken);
        var pages = json.GetProperty("data").EnumerateArray().Select(ToPage).Where(p => p is not null).Select(p => p!).ToList();
        if (pages.Count > 0)
        {
            return pages;
        }

        foreach (var pageId in await GrantedPageIdsAsync(userToken, cancellationToken))
        {
            using var response = await http.GetAsync(Url(pageId, ("fields", PageFields), ("access_token", userToken)), cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                continue; // granted but not readable with this token (e.g. no task on the Page): skip it
            }

            if (ToPage(await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken)) is { } page)
            {
                pages.Add(page);
            }
        }

        return pages;
    }

    private const string PageFields = "id,name,access_token,tasks";

    /// <summary>Page ids listed under the token's granular scopes (pages_show_list / pages_messaging / pages_manage_metadata).</summary>
    private async Task<IReadOnlyList<string>> GrantedPageIdsAsync(string userToken, CancellationToken ct)
    {
        var debug = await GetJsonAsync(Url("debug_token", ("input_token", userToken), ("access_token", $"{O.AppId}|{O.AppSecret}")), ct);
        if (!debug.TryGetProperty("data", out var data) || !data.TryGetProperty("granular_scopes", out var scopes))
        {
            return [];
        }

        string[] pageScopes = ["pages_show_list", "pages_messaging", "pages_manage_metadata"];
        return [.. scopes.EnumerateArray()
            .Where(s => s.TryGetProperty("scope", out var name) && pageScopes.Contains(name.GetString()))
            .SelectMany(s => s.TryGetProperty("target_ids", out var ids) ? ids.EnumerateArray().Select(i => i.GetString()!) : [])
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct(StringComparer.Ordinal)
            .Take(100)];
    }

    /// <summary>A Page row with its Page access token; null when the token is missing (the user cannot manage it).</summary>
    private static FacebookPageInfo? ToPage(JsonElement p) =>
        p.TryGetProperty("access_token", out var token) && token.GetString() is { Length: > 0 } t
            ? new FacebookPageInfo(
                p.GetProperty("id").GetString()!,
                p.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                t,
                p.TryGetProperty("tasks", out var tasks) ? [.. tasks.EnumerateArray().Select(x => x.GetString()!)] : [])
            : null;

    public async Task SubscribeAppAsync(string pageId, string pageToken, CancellationToken cancellationToken)
    {
        EnsureConfigured();
        using var response = await http.PostAsync(Url($"{pageId}/subscribed_apps",
            ("subscribed_fields", "messages,message_echoes,message_deliveries,message_reads"), ("access_token", pageToken)), null, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task UnsubscribeAppAsync(string pageId, string pageToken, CancellationToken cancellationToken)
    {
        EnsureConfigured();
        using var response = await http.DeleteAsync(Url($"{pageId}/subscribed_apps", ("access_token", pageToken)), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<SendResult> SendTextAsync(string pageId, string pageToken, string recipientPsid, string text,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();
        var body = new { recipient = new { id = recipientPsid }, messaging_type = "RESPONSE", message = new { text } };
        HttpResponseMessage response;
        JsonElement json;
        try
        {
            response = await http.PostAsJsonAsync(Url($"{pageId}/messages", ("access_token", pageToken)), body, cancellationToken);
            json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                       || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Network failure, timeout or a non-JSON answer: report it as a failed send (the message is kept as
            // failed and the agent can retry) instead of throwing and leaving the message stuck as queued.
            return new SendResult(null, SendFailure.Other, "graph_unreachable");
        }

        using var _ = response;
        if (response.IsSuccessStatusCode && json.TryGetProperty("message_id", out var id))
        {
            return new SendResult(id.GetString(), SendFailure.None, null);
        }

        var code = json.TryGetProperty("error", out var error) && error.TryGetProperty("code", out var c) ? c.GetInt32() : 0;
        var failure = code switch
        {
            190 => SendFailure.InvalidToken,
            10 or 551 or 1545041 => SendFailure.NotAllowed,
            4 or 613 => SendFailure.RateLimited,
            _ => SendFailure.Other,
        };
        return new SendResult(null, failure, $"graph_{code}");
    }

    public async Task<string?> GetUserNameAsync(string psid, string pageToken, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(Url(psid, ("fields", "first_name,last_name"), ("access_token", pageToken)), cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        var first = json.TryGetProperty("first_name", out var f) ? f.GetString() : null;
        var last = json.TryGetProperty("last_name", out var l) ? l.GetString() : null;
        var name = $"{first} {last}".Trim();
        return name.Length > 0 ? name : null;
    }

    private async Task<JsonElement> GetJsonAsync(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    /// <summary>Throws without including the URL (it contains tokens) or the raw body.</summary>
    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var code = 0;
        try
        {
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            code = json.TryGetProperty("error", out var e) && e.TryGetProperty("code", out var c) ? c.GetInt32() : 0;
        }
        catch (JsonException)
        {
        }

        throw new HttpRequestException($"Meta Graph API error {code} (HTTP {(int)response.StatusCode}).", null, response.StatusCode);
    }

    private void EnsureConfigured()
    {
        if (!O.IsConfigured)
        {
            throw new MetaNotConfiguredException();
        }
    }
}
