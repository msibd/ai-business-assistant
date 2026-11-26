using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using MSI.AI.BusinessAssistant.Domain.Auditing;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.Infrastructure.Identity;

/// <summary>
/// Grants or revokes the platform super admin flag from the server's command line only:
/// <c>dotnet run --project src/backend/MSI.AI.BusinessAssistant.Api -- grant-platform-admin someone@example.com</c>.
/// No HTTP endpoint can do this, so a bug or a stolen session cannot make someone a super admin.
/// The change is audited as a system action.
/// </summary>
public static class PlatformAdminCommand
{
    public const string Grant = "grant-platform-admin";
    public const string Revoke = "revoke-platform-admin";

    public static bool Matches(string[] args) => args is [Grant or Revoke, _];

    /// <returns>Process exit code.</returns>
    public static async Task<int> RunAsync(IServiceProvider services, string[] args, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        var grant = args[0] == Grant;
        var email = args[1].Trim();

        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            await output.WriteLineAsync($"No account with email {email}. Register in the app first.");
            return 1;
        }

        if (grant && !user.EmailConfirmed)
        {
            await output.WriteLineAsync("The email is not verified yet. Open the verification link first.");
            return 1;
        }

        user.IsPlatformAdmin = grant;
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded)
        {
            await output.WriteLineAsync("Could not update the account: " + string.Join("; ", result.Errors.Select(e => e.Code)));
            return 1;
        }

        // Sign the user out everywhere so the new rights apply from the next sign-in.
        await users.UpdateSecurityStampAsync(user);

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.AuditLogs.Add(AuditLog.Record(grant ? "platform_admin.granted" : "platform_admin.revoked", AuditActorType.System,
            null, null, "user", user.Id, null, "command-line", null, null, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync();

        await output.WriteLineAsync(grant
            ? $"{email} is now a platform super admin. Sign in again; two-step sign-in (2FA) must be on to open /admin."
            : $"{email} is no longer a platform super admin.");
        return 0;
    }
}
