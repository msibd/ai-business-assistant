using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.IntegrationTests.Auth;

public sealed class AuthFlowTests(PostgresFixture postgres)
{
    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    [Fact]
    public async Task Register_verify_login_me_logout_happy_path()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var email = NewEmail();

        using var client = await factory.SignedInClientAsync(email, ct, fullName: "Dr. Rahim");

        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/me", ct);
        Assert.Equal(email, me.GetProperty("email").GetString());
        Assert.Equal("Dr. Rahim", me.GetProperty("fullName").GetString());
        Assert.Equal(0, me.GetProperty("memberships").GetArrayLength());

        var logout = await client.PostJsonAsync("/api/v1/auth/logout", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var afterLogout = await client.GetAsync(new Uri("/api/v1/me", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task Auth_cookie_is_HttpOnly_Secure_and_SameSite_Lax()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var email = NewEmail();
        using var signedIn = await factory.SignedInClientAsync(email, ct);

        // Log in again with a raw client to inspect Set-Cookie.
        using var raw = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        await raw.RefreshAntiforgeryAsync(ct);
        var login = await raw.PostJsonAsync("/api/v1/auth/login", new { email, password = ApiClientExtensions.Password }, ct);

        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("msi.auth=", StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Register_with_existing_email_is_indistinguishable_and_creates_no_second_user()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var email = NewEmail();
        using var client = factory.CreateBrowserClient();
        await client.RefreshAntiforgeryAsync(ct);
        var body = new { fullName = "A", email, password = ApiClientExtensions.Password };

        var first = await client.PostJsonAsync("/api/v1/auth/register", body, ct);
        var second = await client.PostJsonAsync("/api/v1/auth/register", body, ct);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        Assert.Single(factory.Email.Sent, m => m.To == email);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Users.CountAsync(u => u.Email == email, ct));
    }

    [Fact]
    public async Task Login_before_verification_says_not_confirmed_only_with_correct_password()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var email = NewEmail();
        using var client = factory.CreateBrowserClient();
        await client.RefreshAntiforgeryAsync(ct);
        await client.PostJsonAsync("/api/v1/auth/register", new { fullName = "A", email, password = ApiClientExtensions.Password }, ct);

        var wrong = await client.PostJsonAsync("/api/v1/auth/login", new { email, password = "wrong-password-123" }, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("invalid_credentials", await wrong.ProblemCodeAsync(ct));

        var right = await client.PostJsonAsync("/api/v1/auth/login", new { email, password = ApiClientExtensions.Password }, ct);
        Assert.Equal(HttpStatusCode.Forbidden, right.StatusCode);
        Assert.Equal("email_not_confirmed", await right.ProblemCodeAsync(ct));
    }

    [Fact]
    public async Task Unknown_email_and_wrong_password_give_the_same_answer()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var client = factory.CreateBrowserClient();
        await client.RefreshAntiforgeryAsync(ct);

        var response = await client.PostJsonAsync("/api/v1/auth/login", new { email = NewEmail(), password = "whatever-123456" }, ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_credentials", await response.ProblemCodeAsync(ct));
    }

    [Fact]
    public async Task Account_locks_after_five_failures_even_for_the_correct_password()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var email = NewEmail();
        using var signedIn = await factory.SignedInClientAsync(email, ct);
        using var client = factory.CreateBrowserClient();
        await client.RefreshAntiforgeryAsync(ct);

        for (var i = 0; i < 5; i++)
        {
            await client.PostJsonAsync("/api/v1/auth/login", new { email, password = "wrong-password-123" }, ct);
        }

        var locked = await client.PostJsonAsync("/api/v1/auth/login", new { email, password = ApiClientExtensions.Password }, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal("locked_out", await locked.ProblemCodeAsync(ct));
    }

    [Fact]
    public async Task Password_reset_changes_password_and_token_is_single_use()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var email = NewEmail();
        using var signedIn = await factory.SignedInClientAsync(email, ct);
        using var client = factory.CreateBrowserClient();
        await client.RefreshAntiforgeryAsync(ct);

        var forgot = await client.PostJsonAsync("/api/v1/auth/forgot-password", new { email }, ct);
        Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
        var token = ApiClientExtensions.ParseResetToken(factory.Email.LastTo(email).TextBody);

        const string newPassword = "a-brand-new-password";
        var reset = await client.PostJsonAsync("/api/v1/auth/reset-password", new { email, token, newPassword }, ct);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        var reuse = await client.PostJsonAsync("/api/v1/auth/reset-password", new { email, token, newPassword = "another-password-99" }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, reuse.StatusCode);
        Assert.Equal("invalid_token", await reuse.ProblemCodeAsync(ct));

        var oldLogin = await client.PostJsonAsync("/api/v1/auth/login", new { email, password = ApiClientExtensions.Password }, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        var newLogin = await client.PostJsonAsync("/api/v1/auth/login", new { email, password = newPassword }, ct);
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [Fact]
    public async Task Forgot_password_for_unknown_email_is_accepted_and_sends_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var client = factory.CreateBrowserClient();
        await client.RefreshAntiforgeryAsync(ct);

        var response = await client.PostJsonAsync("/api/v1/auth/forgot-password", new { email = NewEmail() }, ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Empty(factory.Email.Sent);
    }

    [Fact]
    public async Task State_changing_request_without_antiforgery_token_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var client = factory.CreateBrowserClient();

        var response = await client.PostJsonAsync("/api/v1/auth/login", new { email = NewEmail(), password = "x-123456789" }, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("antiforgery_failed", await response.ProblemCodeAsync(ct));
    }

    [Fact]
    public async Task Invalid_register_input_returns_field_errors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var client = factory.CreateBrowserClient();
        await client.RefreshAntiforgeryAsync(ct);

        var response = await client.PostJsonAsync("/api/v1/auth/register", new { fullName = "", email = "not-an-email", password = "short" }, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        var errors = json.GetProperty("errors");
        Assert.True(errors.TryGetProperty("FullName", out _));
        Assert.True(errors.TryGetProperty("Email", out _));
        Assert.True(errors.TryGetProperty("Password", out _));
    }

    [Fact]
    public async Task Auth_endpoints_are_rate_limited_per_ip()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct, authPermitPerMinute: 3);
        using var client = factory.CreateBrowserClient();
        await client.RefreshAntiforgeryAsync(ct);

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            statuses.Add((await client.PostJsonAsync("/api/v1/auth/forgot-password", new { email = NewEmail() }, ct)).StatusCode);
        }

        Assert.Equal([HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task Security_events_are_written_to_the_audit_log()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var client = await factory.SignedInClientAsync(NewEmail(), ct);

        await using var scope = factory.Services.CreateAsyncScope();
        var actions = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AuditLogs
            .Select(a => a.Action).ToListAsync(ct);

        Assert.Contains("user.registered", actions);
        Assert.Contains("user.email_confirmed", actions);
        Assert.Contains("user.signed_in", actions);
    }
}
