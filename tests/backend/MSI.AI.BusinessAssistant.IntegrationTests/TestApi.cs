using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.IntegrationTests;

/// <summary>Captures outgoing email instead of sending it.</summary>
public sealed class CapturingEmailSender : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public EmailMessage LastTo(string email) => Sent.Last(m => m.To.Equals(email, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The real API over a fresh, migrated PostgreSQL database.</summary>
public sealed class TestApiFactory(string connectionString, int authPermitPerMinute = 1000)
    : WebApplicationFactory<Program>
{
    public CapturingEmailSender Email { get; } = new();

    public FakeMessengerClient Messenger { get; } = new();

    public ScriptedChatClient Model { get; } = new();

    public const string MetaAppSecret = "test-app-secret";
    public const string MetaVerifyToken = "test-verify-token";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:ConnectionString", connectionString);
        builder.UseSetting("App:FrontendBaseUrl", "https://app.test");
        builder.UseSetting("Smtp:Host", "localhost");
        builder.UseSetting("Smtp:FromAddress", "no-reply@test.local");
        builder.UseSetting("RateLimiting:AuthPermitPerMinute", authPermitPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Meta:AppId", "test-app");
        builder.UseSetting("Meta:AppSecret", MetaAppSecret);
        builder.UseSetting("Meta:VerifyToken", MetaVerifyToken);
        builder.UseSetting("Security:TokenEncryption:CurrentVersion", "1");
        builder.UseSetting("Security:TokenEncryption:Keys:1", Convert.ToBase64String(new byte[32].Select((_, i) => (byte)(i + 7)).ToArray()));
        builder.UseSetting("Workers:Enabled", "false"); // tests run jobs explicitly (deterministic)
        builder.UseSetting("AI:Anthropic:ApiKey", "test-key-not-used"); // the model is the scripted fake below
        builder.UseSetting("AI:ReplyDebounceSeconds", "0");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Email);
            services.RemoveAll<IMessengerClient>();
            services.AddSingleton<IMessengerClient>(Messenger);
            services.RemoveAll<IAiChatClientFactory>();
            services.AddSingleton<IAiChatClientFactory>(new ScriptedChatClientFactory(Model));
        });
    }

    /// <summary>
    /// Each test uses its own database, so its connection pool is useless afterwards. Npgsql keeps idle pooled
    /// connections open for a while; with many tests that exhausted PostgreSQL's max_connections (53300).
    /// Clearing this test's pool on dispose closes them right away.
    /// </summary>
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await using var connection = new Npgsql.NpgsqlConnection(connectionString);
        Npgsql.NpgsqlConnection.ClearPool(connection);
    }

    public static async Task<TestApiFactory> CreateMigratedAsync(PostgresFixture postgres, CancellationToken ct,
        int authPermitPerMinute = 1000)
    {
        // Migrate before the app starts (as in production), so startup services find their tables.
        var connectionString = await postgres.CreateDatabaseAsync(ct);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history"))
            .UseSnakeCaseNamingConvention()
            .Options;
        await using (var db = new AppDbContext(options, new MSI.AI.BusinessAssistant.Infrastructure.Tenancy.TenantContext()))
        {
            await db.Database.MigrateAsync(ct);
        }

        return new TestApiFactory(connectionString, authPermitPerMinute);
    }

    /// <summary>HTTPS client (auth cookies are Secure) that keeps cookies, like a browser.</summary>
    public HttpClient CreateBrowserClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
}

/// <summary>Browser-like helpers: CSRF token handling and the register -> verify -> login flow.</summary>
public static partial class ApiClientExtensions
{
    public const string Password = "correct-horse-battery";

    public static async Task RefreshAntiforgeryAsync(this HttpClient client, CancellationToken ct)
    {
        var response = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/antiforgery", ct);
        client.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", response.GetProperty("token").GetString());
    }

    public static async Task<HttpResponseMessage> PostJsonAsync(this HttpClient client, string url, object? body,
        CancellationToken ct) => await client.PostAsJsonAsync(url, body, ct);

    /// <summary>Registers, verifies the email from the captured message, signs in. Returns the client signed in.</summary>
    public static async Task<HttpClient> SignedInClientAsync(this TestApiFactory factory, string email, CancellationToken ct,
        string fullName = "Test User")
    {
        var client = factory.CreateBrowserClient();
        await client.RefreshAntiforgeryAsync(ct);

        var register = await client.PostJsonAsync("/api/v1/auth/register",
            new { fullName, email, password = Password, locale = "en" }, ct);
        Assert.Equal(HttpStatusCode.Accepted, register.StatusCode);

        var (userId, token) = ParseVerifyLink(factory.Email.LastTo(email).TextBody);
        var verify = await client.PostJsonAsync("/api/v1/auth/verify-email", new { userId, token }, ct);
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);

        var login = await client.PostJsonAsync("/api/v1/auth/login", new { email, password = Password }, ct);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // The CSRF token is bound to the user, so get a new one after signing in.
        await client.RefreshAntiforgeryAsync(ct);
        return client;
    }

    public static (Guid UserId, string Token) ParseVerifyLink(string body)
    {
        var match = VerifyLinkRegex().Match(body);
        Assert.True(match.Success, "verification link not found in email");
        return (Guid.Parse(match.Groups["id"].Value), Uri.UnescapeDataString(match.Groups["token"].Value));
    }

    public static string ParseResetToken(string body)
    {
        var match = ResetLinkRegex().Match(body);
        Assert.True(match.Success, "reset link not found in email");
        return Uri.UnescapeDataString(match.Groups["token"].Value);
    }

    public static async Task<string?> ProblemCodeAsync(this HttpResponseMessage response, CancellationToken ct)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        return json.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    [GeneratedRegex(@"verify-email\?userId=(?<id>[0-9a-fA-F-]{36})&token=(?<token>[^\s]+)")]
    private static partial Regex VerifyLinkRegex();

    [GeneratedRegex(@"reset-password\?email=[^&]+&token=(?<token>[^\s]+)")]
    private static partial Regex ResetLinkRegex();
}
