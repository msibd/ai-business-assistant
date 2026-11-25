using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.IntegrationTests.Auth;

public sealed class TwoFactorTests(PostgresFixture postgres)
{
    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private static async Task<(string Key, string[] RecoveryCodes)> EnableAsync(HttpClient client, CancellationToken ct)
    {
        var setup = await client.PostJsonAsync("/api/v1/auth/2fa/setup", null, ct);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var body = await setup.Content.ReadFromJsonAsync<JsonElement>(ct);
        var key = body.GetProperty("sharedKey").GetString()!;
        Assert.StartsWith("otpauth://totp/", body.GetProperty("authenticatorUri").GetString(), StringComparison.Ordinal);

        var enable = await client.PostJsonAsync("/api/v1/auth/2fa/enable", new { code = Totp.Code(key) }, ct);
        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        var codes = (await enable.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("recoveryCodes")
            .EnumerateArray().Select(c => c.GetString()!).ToArray();
        return (key, codes);
    }

    private static async Task<HttpClient> PasswordStepAsync(TestApiFactory factory, string email, CancellationToken ct)
    {
        var client = factory.CreateBrowserClient();
        await client.RefreshAntiforgeryAsync(ct);
        var login = await client.PostJsonAsync("/api/v1/auth/login", new { email, password = ApiClientExtensions.Password }, ct);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True((await login.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("requiresTwoFactor").GetBoolean());
        return client;
    }

    [Fact]
    public async Task Enabling_2FA_then_login_requires_the_code()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var email = NewEmail();
        using var first = await factory.SignedInClientAsync(email, ct);
        var (key, codes) = await EnableAsync(first, ct);
        Assert.Equal(10, codes.Length);

        using var client = await PasswordStepAsync(factory, email, ct);

        // Password alone is not a session.
        var meBefore = await client.GetAsync(new Uri("/api/v1/me", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, meBefore.StatusCode);

        var wrong = await client.PostJsonAsync("/api/v1/auth/login/2fa", new { code = "000000", useRecoveryCode = false }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal("invalid_code", await wrong.ProblemCodeAsync(ct));

        var right = await client.PostJsonAsync("/api/v1/auth/login/2fa", new { code = Totp.Code(key), useRecoveryCode = false }, ct);
        Assert.Equal(HttpStatusCode.NoContent, right.StatusCode);

        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/me", ct);
        Assert.True(me.GetProperty("twoFactorEnabled").GetBoolean());
    }

    [Fact]
    public async Task Recovery_code_works_once()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var email = NewEmail();
        using var first = await factory.SignedInClientAsync(email, ct);
        var (_, codes) = await EnableAsync(first, ct);

        using var client = await PasswordStepAsync(factory, email, ct);
        var ok = await client.PostJsonAsync("/api/v1/auth/login/2fa", new { code = codes[0], useRecoveryCode = true }, ct);
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);

        using var again = await PasswordStepAsync(factory, email, ct);
        var reused = await again.PostJsonAsync("/api/v1/auth/login/2fa", new { code = codes[0], useRecoveryCode = true }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);
    }

    [Fact]
    public async Task Second_factor_without_password_step_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var client = factory.CreateBrowserClient();
        await client.RefreshAntiforgeryAsync(ct);

        var response = await client.PostJsonAsync("/api/v1/auth/login/2fa", new { code = "123456", useRecoveryCode = false }, ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("no_pending_sign_in", await response.ProblemCodeAsync(ct));
    }

    [Fact]
    public async Task Enable_with_wrong_code_fails_and_disable_requires_a_valid_code()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var client = await factory.SignedInClientAsync(NewEmail(), ct);

        await client.PostJsonAsync("/api/v1/auth/2fa/setup", null, ct);
        var badEnable = await client.PostJsonAsync("/api/v1/auth/2fa/enable", new { code = "000000" }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, badEnable.StatusCode);

        var (key, _) = await EnableAsync(client, ct);

        var badDisable = await client.PostJsonAsync("/api/v1/auth/2fa/disable", new { code = "000000" }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, badDisable.StatusCode);
        var disable = await client.PostJsonAsync("/api/v1/auth/2fa/disable", new { code = Totp.Code(key) }, ct);
        Assert.Equal(HttpStatusCode.NoContent, disable.StatusCode);

        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/me", ct);
        Assert.False(me.GetProperty("twoFactorEnabled").GetBoolean());
    }

    [Fact]
    public async Task Authenticator_key_and_recovery_codes_are_encrypted_in_the_database()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var email = NewEmail();
        using var client = await factory.SignedInClientAsync(email, ct);
        var (key, codes) = await EnableAsync(client, ct);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(ct);
        var values = await db.UserTokens.Where(t => t.UserId == userId).Select(t => t.Value!).ToListAsync(ct);

        Assert.NotEmpty(values);
        Assert.All(values, v => Assert.StartsWith("dp1:", v, StringComparison.Ordinal));
        Assert.DoesNotContain(values, v => v.Contains(key.Replace(" ", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(values, v => v.Contains(codes[0], StringComparison.Ordinal));
    }
}
