using FluentValidation;
using Microsoft.AspNetCore.Antiforgery;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Application.Features.Organizations;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Api.Endpoints;

/// <summary>Maps application results to HTTP responses (RFC 9457 ProblemDetails with a stable "code").</summary>
internal static class ResultHttp
{
    public static IResult ToProblem(this Result result)
    {
        var first = result.FirstError;
        if (first.Type == ErrorType.Validation)
        {
            var errors = result.Errors
                .GroupBy(e => e.Field ?? string.Empty)
                .ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray());
            return TypedResults.ValidationProblem(errors, title: first.Message,
                extensions: new Dictionary<string, object?> { ["code"] = first.Code });
        }

        var status = first.Type switch
        {
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };
        return TypedResults.Problem(title: first.Message, statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = first.Code });
    }

    public static IResult NoContentOrProblem(this Result result) =>
        result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();

    public static IResult AcceptedOrProblem(this Result result) =>
        result.IsSuccess ? TypedResults.Accepted((string?)null) : result.ToProblem();

    public static IResult OkOrProblem<T>(this Result<T> result) =>
        result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();
}

internal static class EndpointFilters
{
    /// <summary>Validates the request body of type <typeparamref name="T"/> with its FluentValidation validator.</summary>
    public static RouteHandlerBuilder Validate<T>(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var argument = context.Arguments.OfType<T>().FirstOrDefault();
            if (argument is null)
            {
                return TypedResults.Problem(title: "Request body is required.", statusCode: StatusCodes.Status400BadRequest,
                    extensions: new Dictionary<string, object?> { ["code"] = "body_required" });
            }

            var validator = context.HttpContext.RequestServices.GetRequiredService<IValidator<T>>();
            var validation = await validator.ValidateAsync(argument, context.HttpContext.RequestAborted);
            if (!validation.IsValid)
            {
                return TypedResults.ValidationProblem(validation.ToDictionary(),
                    extensions: new Dictionary<string, object?> { ["code"] = "validation_failed" });
            }

            return await next(context);
        });

    /// <summary>
    /// Requires an active membership with at least <paramref name="role"/> in the route's {orgId},
    /// and sets the tenant context for the rest of the request.
    /// </summary>
    public static TBuilder RequireOrganizationRole<TBuilder>(this TBuilder builder, OrganizationRole role)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            if (!Guid.TryParse(context.HttpContext.GetRouteValue("orgId")?.ToString(), out var orgId))
            {
                return TypedResults.NotFound();
            }

            var access = context.HttpContext.RequestServices.GetRequiredService<TenantAccess>();
            var result = await access.EnterAsync(orgId, role, context.HttpContext.RequestAborted);
            return result.IsSuccess ? await next(context) : result.ToProblem();
        });

    /// <summary>
    /// Platform super admin only, and only with two-step sign-in on (checked on every request, from the database,
    /// so revoking the flag or turning 2FA off takes effect immediately).
    /// </summary>
    public static TBuilder RequirePlatformAdmin<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var userId = http.RequestServices.GetRequiredService<Application.Abstractions.ICurrentUser>().UserId;
            var user = userId is { } id
                ? await http.RequestServices.GetRequiredService<Application.Abstractions.IIdentityService>().FindByIdAsync(id, http.RequestAborted)
                : null;
            if (user is not { IsPlatformAdmin: true })
            {
                // 404, not 403: the admin area does not reveal that it exists to other accounts.
                return TypedResults.NotFound();
            }

            if (!user.TwoFactorEnabled)
            {
                return TypedResults.Problem(title: "Turn on two-step sign-in to use the platform admin area.",
                    statusCode: StatusCodes.Status403Forbidden,
                    extensions: new Dictionary<string, object?> { ["code"] = "two_factor_required" });
            }

            return await next(context);
        });

    /// <summary>
    /// CSRF protection for cookie-authenticated JSON APIs: state-changing requests must carry the
    /// antiforgery token (header X-XSRF-TOKEN) obtained from GET /api/v1/auth/antiforgery.
    /// </summary>
    public static RouteGroupBuilder RequireAntiforgeryForUnsafeMethods(this RouteGroupBuilder group) =>
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method) ||
                HttpMethods.IsOptions(http.Request.Method))
            {
                return await next(context);
            }

            var antiforgery = http.RequestServices.GetRequiredService<IAntiforgery>();
            if (!await antiforgery.IsRequestValidAsync(http))
            {
                return TypedResults.Problem(title: "Missing or invalid antiforgery token.",
                    statusCode: StatusCodes.Status400BadRequest,
                    extensions: new Dictionary<string, object?> { ["code"] = "antiforgery_failed" });
            }

            return await next(context);
        });
}
