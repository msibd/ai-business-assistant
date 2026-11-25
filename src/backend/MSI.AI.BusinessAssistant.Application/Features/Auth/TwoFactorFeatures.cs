using FluentValidation;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;

namespace MSI.AI.BusinessAssistant.Application.Features.Auth;

public sealed record TwoFactorCodeRequest(string Code);

public sealed record TwoFactorLoginRequest(string Code, bool UseRecoveryCode);

public sealed record RecoveryCodesResponse(IReadOnlyList<string> RecoveryCodes);

public sealed class TwoFactorCodeRequestValidator : AbstractValidator<TwoFactorCodeRequest>
{
    public TwoFactorCodeRequestValidator() =>
        RuleFor(x => x.Code).NotEmpty().Matches("^[0-9]{6}$").WithMessage("Enter the 6-digit code from your authenticator app.");
}

public sealed class TwoFactorLoginRequestValidator : AbstractValidator<TwoFactorLoginRequest>
{
    public TwoFactorLoginRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Code).Matches("^[0-9]{6}$").When(x => !x.UseRecoveryCode)
            .WithMessage("Enter the 6-digit code from your authenticator app.");
    }
}

internal static class TwoFactorErrors
{
    public static readonly Error InvalidCode = Error.Validation("invalid_code", "The code is incorrect or has expired.", "code");
    public static readonly Error AlreadyEnabled = Error.Conflict("two_factor_already_enabled", "Two-factor authentication is already on.");
    public static readonly Error NotEnabled = Error.Conflict("two_factor_not_enabled", "Two-factor authentication is not on.");
    public static readonly Error NotAuthenticated = Error.Unauthorized("not_authenticated", "Please sign in.");
}

/// <summary>Step 1: create an authenticator key for the user to scan (QR code built by the frontend from the URI).</summary>
public sealed class SetupTwoFactorHandler(IIdentityService identity, ICurrentUser currentUser)
{
    public async Task<Result<AuthenticatorSetup>> HandleAsync(CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId || await identity.FindByIdAsync(userId, ct) is not { } user)
        {
            return TwoFactorErrors.NotAuthenticated;
        }

        if (user.TwoFactorEnabled)
        {
            return TwoFactorErrors.AlreadyEnabled;
        }

        return await identity.ResetAuthenticatorAsync(userId, ct);
    }
}

/// <summary>Step 2: confirm one code from the app, then turn 2FA on and return recovery codes (shown once).</summary>
public sealed class EnableTwoFactorHandler(IIdentityService identity, ICurrentUser currentUser, AuditTrail audit, IAppDbContext db)
{
    public async Task<Result<RecoveryCodesResponse>> HandleAsync(TwoFactorCodeRequest request, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId || await identity.FindByIdAsync(userId, ct) is not { } user)
        {
            return TwoFactorErrors.NotAuthenticated;
        }

        if (user.TwoFactorEnabled)
        {
            return TwoFactorErrors.AlreadyEnabled;
        }

        if (!await identity.VerifyAuthenticatorCodeAsync(userId, request.Code, ct))
        {
            return TwoFactorErrors.InvalidCode;
        }

        var codes = await identity.EnableTwoFactorAsync(userId, ct);
        audit.Record(AuditActions.TwoFactorEnabled, null, "user", userId);
        await db.SaveChangesAsync(ct);
        return new RecoveryCodesResponse(codes);
    }
}

/// <summary>Turning 2FA off requires a current code, so a stolen session alone cannot remove it.</summary>
public sealed class DisableTwoFactorHandler(IIdentityService identity, ICurrentUser currentUser, AuditTrail audit, IAppDbContext db)
{
    public async Task<Result> HandleAsync(TwoFactorCodeRequest request, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId || await identity.FindByIdAsync(userId, ct) is not { } user)
        {
            return TwoFactorErrors.NotAuthenticated;
        }

        if (!user.TwoFactorEnabled)
        {
            return TwoFactorErrors.NotEnabled;
        }

        if (!await identity.VerifyAuthenticatorCodeAsync(userId, request.Code, ct))
        {
            return TwoFactorErrors.InvalidCode;
        }

        await identity.DisableTwoFactorAsync(userId, ct);
        audit.Record(AuditActions.TwoFactorDisabled, null, "user", userId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Completes a sign-in that is waiting for the second factor.</summary>
public sealed class TwoFactorLoginHandler(IIdentityService identity, AuditTrail audit, IAppDbContext db)
{
    public async Task<Result> HandleAsync(TwoFactorLoginRequest request, CancellationToken ct)
    {
        // Identity recovery codes contain a hyphen ("ab12c-d34ef"), so only spaces are removed.
        var code = request.Code.Replace(" ", string.Empty, StringComparison.Ordinal);
        var (result, userId) = await identity.CompleteTwoFactorSignInAsync(code, request.UseRecoveryCode, ct);

        switch (result)
        {
            case TwoFactorCheckResult.NoPendingSignIn:
                return Error.Unauthorized("no_pending_sign_in", "Sign in with your password first.");
            case TwoFactorCheckResult.LockedOut:
                audit.Record(AuditActions.UserLockedOut, null, "user", userId, actorUserId: userId);
                await db.SaveChangesAsync(ct);
                return Error.Unauthorized("locked_out", "Too many failed attempts. Try again later.");
            case TwoFactorCheckResult.Failed:
                audit.Record(AuditActions.TwoFactorFailed, null, "user", userId, actorUserId: userId);
                await db.SaveChangesAsync(ct);
                return TwoFactorErrors.InvalidCode;
        }

        audit.Record(request.UseRecoveryCode ? AuditActions.RecoveryCodeUsed : AuditActions.UserSignedIn, null, "user",
            userId, actorUserId: userId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
