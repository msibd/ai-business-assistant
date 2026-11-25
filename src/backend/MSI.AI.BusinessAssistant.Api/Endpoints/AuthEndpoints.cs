using Microsoft.AspNetCore.Antiforgery;
using MSI.AI.BusinessAssistant.Application.Features.Auth;

namespace MSI.AI.BusinessAssistant.Api.Endpoints;

internal static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";

    public static void MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Auth");

        // Issues the CSRF token. Call again after login/logout: the token is bound to the signed-in user.
        auth.MapGet("/antiforgery", (HttpContext http, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(http);
            return TypedResults.Ok(new { token = tokens.RequestToken });
        });

        auth.MapPost("/register", async (RegisterRequest request, RegisterHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).AcceptedOrProblem())
            .Validate<RegisterRequest>()
            .RequireRateLimiting(RateLimitPolicy);

        auth.MapPost("/verify-email", async (VerifyEmailRequest request, VerifyEmailHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).NoContentOrProblem())
            .Validate<VerifyEmailRequest>()
            .RequireRateLimiting(RateLimitPolicy);

        auth.MapPost("/resend-verification", async (EmailOnlyRequest request, ResendVerificationHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).AcceptedOrProblem())
            .Validate<EmailOnlyRequest>()
            .RequireRateLimiting(RateLimitPolicy);

        // 200 { requiresTwoFactor }. When true, finish with POST /auth/login/2fa.
        auth.MapPost("/login", async (LoginRequest request, LoginHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).OkOrProblem())
            .Validate<LoginRequest>()
            .RequireRateLimiting(RateLimitPolicy);

        auth.MapPost("/login/2fa", async (TwoFactorLoginRequest request, TwoFactorLoginHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).NoContentOrProblem())
            .Validate<TwoFactorLoginRequest>()
            .RequireRateLimiting(RateLimitPolicy);

        var twoFactor = auth.MapGroup("/2fa").RequireAuthorization();
        twoFactor.MapPost("/setup", async (SetupTwoFactorHandler handler, CancellationToken ct) =>
            (await handler.HandleAsync(ct)).OkOrProblem());
        twoFactor.MapPost("/enable", async (TwoFactorCodeRequest request, EnableTwoFactorHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).OkOrProblem())
            .Validate<TwoFactorCodeRequest>()
            .RequireRateLimiting(RateLimitPolicy);
        twoFactor.MapPost("/disable", async (TwoFactorCodeRequest request, DisableTwoFactorHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).NoContentOrProblem())
            .Validate<TwoFactorCodeRequest>()
            .RequireRateLimiting(RateLimitPolicy);

        auth.MapPost("/logout", async (LogoutHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(ct)).NoContentOrProblem())
            .RequireAuthorization();

        auth.MapPost("/forgot-password", async (EmailOnlyRequest request, ForgotPasswordHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).AcceptedOrProblem())
            .Validate<EmailOnlyRequest>()
            .RequireRateLimiting(RateLimitPolicy);

        auth.MapPost("/reset-password", async (ResetPasswordRequest request, ResetPasswordHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).NoContentOrProblem())
            .Validate<ResetPasswordRequest>()
            .RequireRateLimiting(RateLimitPolicy);

        api.MapGet("/me", async (GetMeHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(ct)).OkOrProblem())
            .RequireAuthorization()
            .WithTags("Auth");
    }
}
