using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;

namespace MSI.AI.BusinessAssistant.Application.Features.Auth;

// ---------- Requests ----------

public sealed record RegisterRequest(string FullName, string Email, string Password, string? Locale);

public sealed record VerifyEmailRequest(Guid UserId, string Token);

public sealed record EmailOnlyRequest(string Email);

public sealed record LoginRequest(string Email, string Password);

public sealed record ResetPasswordRequest(string Email, string Token, string NewPassword);

// ---------- Validators ----------

internal static class AuthRules
{
    public const int PasswordMinLength = 10;
    public const int PasswordMaxLength = 128;

    public static IRuleBuilderOptions<T, string> ValidEmail<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().MaximumLength(256).EmailAddress();

    public static IRuleBuilderOptions<T, string> ValidNewPassword<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().MinimumLength(PasswordMinLength).MaximumLength(PasswordMaxLength);
}

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.Password).ValidNewPassword();
        RuleFor(x => x.Locale).Must(l => l is null or "bn" or "en").WithMessage("Locale must be 'bn' or 'en'.");
    }
}

public sealed class VerifyEmailRequestValidator : AbstractValidator<VerifyEmailRequest>
{
    public VerifyEmailRequestValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.Token).NotEmpty().MaximumLength(2000);
    }
}

public sealed class EmailOnlyRequestValidator : AbstractValidator<EmailOnlyRequest>
{
    public EmailOnlyRequestValidator() => RuleFor(x => x.Email).ValidEmail();
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.Password).NotEmpty().MaximumLength(AuthRules.PasswordMaxLength);
    }
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.Token).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.NewPassword).ValidNewPassword();
    }
}

// ---------- Handlers ----------

/// <summary>
/// Creates an unverified account and sends a verification email.
/// Always reports success to the caller, so the endpoint cannot be used to discover registered emails.
/// </summary>
public sealed class RegisterHandler(
    IIdentityService identity,
    IEmailSender email,
    IAppLinks links,
    AuditTrail audit,
    IAppDbContext db)
{
    public async Task<Result> HandleAsync(RegisterRequest request, CancellationToken ct)
    {
        var existing = await identity.FindByEmailAsync(request.Email, ct);
        if (existing is not null)
        {
            return Result.Success();
        }

        var created = await identity.CreateUserAsync(request.FullName, request.Email, request.Password,
            request.Locale ?? "bn", ct);
        if (!created.IsSuccess)
        {
            return Result.Failure(created.Errors);
        }

        var user = (await identity.FindByIdAsync(created.Value, ct))!;
        var token = await identity.CreateEmailConfirmationTokenAsync(user.Id, ct);
        await email.SendAsync(AuthEmails.VerifyEmail(user, links.VerifyEmail(user.Id, token)), ct);

        audit.Record(AuditActions.UserRegistered, null, "user", user.Id, actorUserId: user.Id);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed class VerifyEmailHandler(IIdentityService identity, AuditTrail audit, IAppDbContext db)
{
    public async Task<Result> HandleAsync(VerifyEmailRequest request, CancellationToken ct)
    {
        if (!await identity.ConfirmEmailAsync(request.UserId, request.Token, ct))
        {
            return Error.Validation("invalid_token", "The verification link is invalid or has expired.", "token");
        }

        audit.Record(AuditActions.UserEmailConfirmed, null, "user", request.UserId, actorUserId: request.UserId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Re-sends the verification email if the account exists and is unverified. Always succeeds.</summary>
public sealed class ResendVerificationHandler(IIdentityService identity, IEmailSender email, IAppLinks links)
{
    public async Task<Result> HandleAsync(EmailOnlyRequest request, CancellationToken ct)
    {
        var user = await identity.FindByEmailAsync(request.Email, ct);
        if (user is { EmailConfirmed: false })
        {
            var token = await identity.CreateEmailConfirmationTokenAsync(user.Id, ct);
            await email.SendAsync(AuthEmails.VerifyEmail(user, links.VerifyEmail(user.Id, token)), ct);
        }

        return Result.Success();
    }
}

public sealed record LoginResponse(bool RequiresTwoFactor);

/// <summary>
/// Password sign-in with lockout. The "email not verified" answer is only given after the password was
/// correct, so it never reveals whether an email is registered. Accounts with 2FA get a pending sign-in
/// that must be completed with a TOTP or recovery code.
/// </summary>
public sealed class LoginHandler(IIdentityService identity, AuditTrail audit, IAppDbContext db)
{
    private static readonly Error InvalidCredentials =
        Error.Unauthorized("invalid_credentials", "Email or password is incorrect.");

    public async Task<Result<LoginResponse>> HandleAsync(LoginRequest request, CancellationToken ct)
    {
        var user = await identity.FindByEmailAsync(request.Email, ct);
        if (user is null)
        {
            return InvalidCredentials;
        }

        var check = await identity.CheckPasswordAsync(user.Id, request.Password, ct);
        switch (check)
        {
            case PasswordCheckResult.LockedOut:
                audit.Record(AuditActions.UserLockedOut, null, "user", user.Id, actorUserId: user.Id);
                await db.SaveChangesAsync(ct);
                return Error.Unauthorized("locked_out",
                    "Too many failed attempts. Try again later or reset your password.");
            case PasswordCheckResult.Failed:
                audit.Record(AuditActions.UserSignInFailed, null, "user", user.Id, actorUserId: user.Id);
                await db.SaveChangesAsync(ct);
                return InvalidCredentials;
        }

        if (!user.EmailConfirmed)
        {
            return Error.Forbidden("email_not_confirmed", "Please verify your email address first.");
        }

        if (user.TwoFactorEnabled)
        {
            await identity.BeginTwoFactorSignInAsync(user.Id, ct);
            return new LoginResponse(RequiresTwoFactor: true);
        }

        await identity.SignInAsync(user.Id, ct);
        audit.Record(AuditActions.UserSignedIn, null, "user", user.Id, actorUserId: user.Id);
        await db.SaveChangesAsync(ct);
        return new LoginResponse(RequiresTwoFactor: false);
    }
}

public sealed class LogoutHandler(IIdentityService identity, AuditTrail audit, IAppDbContext db, ICurrentUser currentUser)
{
    public async Task<Result> HandleAsync(CancellationToken ct)
    {
        await identity.SignOutAsync();
        if (currentUser.UserId is { } userId)
        {
            audit.Record(AuditActions.UserSignedOut, null, "user", userId);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success();
    }
}

/// <summary>Sends a reset link to verified accounts. Always succeeds (no account discovery).</summary>
public sealed class ForgotPasswordHandler(
    IIdentityService identity,
    IEmailSender email,
    IAppLinks links,
    AuditTrail audit,
    IAppDbContext db)
{
    public async Task<Result> HandleAsync(EmailOnlyRequest request, CancellationToken ct)
    {
        var user = await identity.FindByEmailAsync(request.Email, ct);
        if (user is { EmailConfirmed: true })
        {
            var token = await identity.CreatePasswordResetTokenAsync(user.Id, ct);
            await email.SendAsync(AuthEmails.ResetPassword(user, links.ResetPassword(user.Email, token)), ct);
            audit.Record(AuditActions.UserPasswordResetRequested, null, "user", user.Id, actorUserId: user.Id);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success();
    }
}

public sealed class ResetPasswordHandler(IIdentityService identity, AuditTrail audit, IAppDbContext db)
{
    private static readonly Error InvalidToken =
        Error.Validation("invalid_token", "The reset link is invalid or has expired.", "token");

    public async Task<Result> HandleAsync(ResetPasswordRequest request, CancellationToken ct)
    {
        var user = await identity.FindByEmailAsync(request.Email, ct);
        if (user is null)
        {
            return InvalidToken;
        }

        var reset = await identity.ResetPasswordAsync(user.Id, request.Token, request.NewPassword, ct);
        if (!reset.IsSuccess)
        {
            return reset;
        }

        audit.Record(AuditActions.UserPasswordReset, null, "user", user.Id, actorUserId: user.Id);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------- Me ----------

public sealed record MembershipDto(Guid OrganizationId, string Name, string Slug, string Role, Guid MemberId);

public sealed record MeResponse(Guid Id, string Email, string FullName, string Locale, bool TwoFactorEnabled,
    IReadOnlyList<MembershipDto> Memberships, bool IsPlatformAdmin = false);

/// <summary>
/// The signed-in user and their organizations. This query is deliberately cross-tenant, so it bypasses
/// the tenant filter and restricts rows by the current user id instead.
/// </summary>
public sealed class GetMeHandler(IIdentityService identity, IAppDbContext db, ICurrentUser currentUser)
{
    public async Task<Result<MeResponse>> HandleAsync(CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId || await identity.FindByIdAsync(userId, ct) is not { } user)
        {
            return Error.Unauthorized("not_authenticated", "Please sign in.");
        }

        var memberships = await db.OrganizationMembers
            .IgnoreQueryFilters([QueryFilterNames.Tenant])
            .Where(m => m.UserId == userId && m.Status == Domain.Organizations.MemberStatus.Active)
            .Join(db.Organizations, m => m.OrganizationId, o => o.Id, (m, o) => new { o.Id, o.Name, o.Slug, m.Role, MemberId = m.Id })
            .OrderBy(x => x.Name)
            .ToListAsync(ct);

        return new MeResponse(user.Id, user.Email, user.FullName, user.Locale, user.TwoFactorEnabled,
            [.. memberships.Select(m => new MembershipDto(m.Id, m.Name, m.Slug, m.Role.ToString().ToLowerInvariant(), m.MemberId))],
            user.IsPlatformAdmin);
    }
}
