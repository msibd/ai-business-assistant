using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;

namespace MSI.AI.BusinessAssistant.Infrastructure.Identity;

/// <summary>Adapter from the application's identity needs to ASP.NET Core Identity.</summary>
internal sealed class IdentityService(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    TimeProvider clock) : IIdentityService
{
    public async Task<Result<Guid>> CreateUserAsync(string fullName, string email, string password, string locale,
        CancellationToken cancellationToken)
    {
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = fullName.Trim(),
            Locale = locale,
            CreatedAt = clock.GetUtcNow(),
        };

        var result = await users.CreateAsync(user, password);
        return result.Succeeded ? user.Id : Result<Guid>.Failure(ToErrors(result));
    }

    public async Task<UserIdentity?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        Map(await users.FindByEmailAsync(email));

    public async Task<UserIdentity?> FindByIdAsync(Guid userId, CancellationToken cancellationToken) =>
        Map(await users.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken));

    public async Task<string> CreateEmailConfirmationTokenAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await GetAsync(userId, cancellationToken);
        return Encode(await users.GenerateEmailConfirmationTokenAsync(user));
    }

    public async Task<bool> ConfirmEmailAsync(Guid userId, string token, CancellationToken cancellationToken)
    {
        var user = await users.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null || Decode(token) is not { } raw)
        {
            return false;
        }

        if (user.EmailConfirmed)
        {
            return true;
        }

        return (await users.ConfirmEmailAsync(user, raw)).Succeeded;
    }

    public async Task<PasswordCheckResult> CheckPasswordAsync(Guid userId, string password,
        CancellationToken cancellationToken)
    {
        var user = await GetAsync(userId, cancellationToken);

        // Lockout is checked before the password so a locked account cannot be probed.
        if (await users.IsLockedOutAsync(user))
        {
            return PasswordCheckResult.LockedOut;
        }

        if (await users.CheckPasswordAsync(user, password))
        {
            await users.ResetAccessFailedCountAsync(user);
            return PasswordCheckResult.Succeeded;
        }

        await users.AccessFailedAsync(user);
        return await users.IsLockedOutAsync(user) ? PasswordCheckResult.LockedOut : PasswordCheckResult.Failed;
    }

    public async Task SignInAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await GetAsync(userId, cancellationToken);
        user.LastLoginAt = clock.GetUtcNow();
        await users.UpdateAsync(user);
        await signIn.SignInAsync(user, isPersistent: true);
    }

    public Task SignOutAsync() => signIn.SignOutAsync();

    public async Task<string> CreatePasswordResetTokenAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await GetAsync(userId, cancellationToken);
        return Encode(await users.GeneratePasswordResetTokenAsync(user));
    }

    public async Task<Result> ResetPasswordAsync(Guid userId, string token, string newPassword,
        CancellationToken cancellationToken)
    {
        var user = await GetAsync(userId, cancellationToken);
        if (Decode(token) is not { } raw)
        {
            return Error.Validation("invalid_token", "The reset link is invalid or has expired.", "token");
        }

        var result = await users.ResetPasswordAsync(user, raw, newPassword);
        if (!result.Succeeded)
        {
            return result.Errors.Any(e => e.Code == "InvalidToken")
                ? Error.Validation("invalid_token", "The reset link is invalid or has expired.", "token")
                : Result.Failure(ToErrors(result));
        }

        // A successful reset also ends a lockout. ResetPasswordAsync already rotated the security stamp,
        // which signs the user out everywhere else.
        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
        return Result.Success();
    }

    public string NormalizeEmail(string email) => users.NormalizeEmail(email) ?? string.Empty;

    // ----- Two-factor (TOTP) -----

    private const string Issuer = "MSI AI Assistant";

    public async Task<AuthenticatorSetup> ResetAuthenticatorAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await GetAsync(userId, cancellationToken);
        await users.ResetAuthenticatorKeyAsync(user);
        var key = await users.GetAuthenticatorKeyAsync(user)
                  ?? throw new InvalidOperationException("Authenticator key was not created.");
        var label = Uri.EscapeDataString($"{Issuer}:{user.Email}");
        var uri = $"otpauth://totp/{label}?secret={key}&issuer={Uri.EscapeDataString(Issuer)}&digits=6";
        return new AuthenticatorSetup(FormatKey(key), uri);
    }

    public async Task<bool> VerifyAuthenticatorCodeAsync(Guid userId, string code, CancellationToken cancellationToken)
    {
        var user = await GetAsync(userId, cancellationToken);
        return await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code);
    }

    public async Task<IReadOnlyList<string>> EnableTwoFactorAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await GetAsync(userId, cancellationToken);
        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
        return [.. codes ?? []];
    }

    public async Task DisableTwoFactorAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await GetAsync(userId, cancellationToken);
        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user); // the old key in the app stops working
    }

    public async Task BeginTwoFactorSignInAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Same short-lived cookie Identity uses between the password and the second factor.
        var identity = new ClaimsIdentity(IdentityConstants.TwoFactorUserIdScheme);
        identity.AddClaim(new Claim(ClaimTypes.Name, userId.ToString()));
        await signIn.Context.SignInAsync(IdentityConstants.TwoFactorUserIdScheme, new ClaimsPrincipal(identity));
    }

    public async Task<(TwoFactorCheckResult Result, Guid? UserId)> CompleteTwoFactorSignInAsync(string code,
        bool isRecoveryCode, CancellationToken cancellationToken)
    {
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
        {
            return (TwoFactorCheckResult.NoPendingSignIn, null);
        }

        var result = isRecoveryCode
            ? await signIn.TwoFactorRecoveryCodeSignInAsync(code)
            : await signIn.TwoFactorAuthenticatorSignInAsync(code, isPersistent: true, rememberClient: false);

        if (result.Succeeded)
        {
            user.LastLoginAt = clock.GetUtcNow();
            await users.UpdateAsync(user);
            return (TwoFactorCheckResult.Succeeded, user.Id);
        }

        return (result.IsLockedOut ? TwoFactorCheckResult.LockedOut : TwoFactorCheckResult.Failed, user.Id);
    }

    private static string FormatKey(string key) =>
        string.Join(' ', Enumerable.Range(0, (key.Length + 3) / 4)
            .Select(i => key.Substring(i * 4, Math.Min(4, key.Length - (i * 4))))).ToLowerInvariant();

    private async Task<ApplicationUser> GetAsync(Guid userId, CancellationToken cancellationToken) =>
        await users.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken)
        ?? throw new InvalidOperationException("User not found.");

    private static UserIdentity? Map(ApplicationUser? user) => user is null
        ? null
        : new UserIdentity(user.Id, user.Email!, user.FullName, user.EmailConfirmed, user.Locale, user.TwoFactorEnabled,
            user.IsPlatformAdmin);

    private static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    private static string? Decode(string token)
    {
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static Error[] ToErrors(IdentityResult result) =>
        [.. result.Errors.Select(e => Error.Validation(
            e.Code == "DuplicateEmail" || e.Code == "DuplicateUserName" ? "email_taken" : "password_rejected",
            e.Description,
            e.Code.StartsWith("Password", StringComparison.Ordinal) ? "password" : "email"))];
}
