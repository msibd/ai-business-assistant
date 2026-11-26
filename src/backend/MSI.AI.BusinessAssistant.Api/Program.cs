using System.Diagnostics;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using MSI.AI.BusinessAssistant.Api.Endpoints;
using MSI.AI.BusinessAssistant.Api.Infrastructure;
using MSI.AI.BusinessAssistant.Api.Realtime;
using MSI.AI.BusinessAssistant.Application;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// Cookies are Secure everywhere except local development over http://localhost
// (ASP.NET antiforgery refuses to issue a Secure-only cookie on a plain-HTTP request).
var cookieSecurePolicy = builder.Environment.IsDevelopment()
    ? CookieSecurePolicy.SameAsRequest
    : CookieSecurePolicy.Always;

builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["traceId"] =
            Activity.Current?.Id ?? context.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddOpenApi();

// Trust X-Forwarded-* only from the configured reverse proxy networks (Nginx).
var proxy = config.GetSection(ReverseProxyOptions.SectionName).Get<ReverseProxyOptions>() ?? new ReverseProxyOptions();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    foreach (var cidr in proxy.KnownNetworks)
    {
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
    }
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(config);

// Authentication: ASP.NET Core Identity cookie (docs/ARCHITECTURE.md §4, decision D8 option A).
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "msi.auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = cookieSecurePolicy;
    options.Cookie.SameSite = SameSiteMode.Lax;
    // Production: ".example.com" so the Next.js server (app.) can forward the cookie to the API (api.).
    options.Cookie.Domain = config["Auth:CookieDomain"] is { Length: > 0 } domain ? domain : null;
    options.ExpireTimeSpan = TimeSpan.FromHours(12);
    options.SlidingExpiration = true;
    // An API answers with status codes, never with redirects to a login page.
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});
// Pending two-factor sign-in cookie (between password and code): short-lived and Secure.
builder.Services.Configure<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(
    IdentityConstants.TwoFactorUserIdScheme, options =>
    {
        options.Cookie.Name = "msi.2fa";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = cookieSecurePolicy;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
    });
builder.Services.AddAuthorization();
builder.Services.AddSignalR();
builder.Services.AddSingleton<IInboxNotifier, SignalRInboxNotifier>();

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-XSRF-TOKEN";
    options.Cookie.Name = "msi.af";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = cookieSecurePolicy;
    options.Cookie.SameSite = SameSiteMode.Strict;
});

var allowedOrigins = config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(allowedOrigins)
    .AllowCredentials()
    // Idempotency-Key: inbox replies. X-Requested-With / X-SignalR-User-Agent: the SignalR client's negotiate call.
    .WithHeaders("Content-Type", "X-XSRF-TOKEN", "Idempotency-Key", "X-Requested-With", "X-SignalR-User-Agent")
    .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")));

var authPermitPerMinute = config.GetValue("RateLimiting:AuthPermitPerMinute", 10);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AuthEndpoints.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = authPermitPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));
});

var app = builder.Build();

// Server-only maintenance command (not reachable over HTTP): grant/revoke the platform super admin flag.
if (MSI.AI.BusinessAssistant.Infrastructure.Identity.PlatformAdminCommand.Matches(args))
{
    Environment.ExitCode = await MSI.AI.BusinessAssistant.Infrastructure.Identity.PlatformAdminCommand.RunAsync(app.Services, args, Console.Out);
    return;
}

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Liveness: the process is up. No dependencies, so a database outage does not restart the container.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
// Readiness: dependencies (database) are reachable.
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(MSI.AI.BusinessAssistant.Infrastructure.DependencyInjection.ReadyTag),
});

var api = app.MapGroup("/api/v1").RequireAntiforgeryForUnsafeMethods();
api.MapAuthEndpoints();
api.MapOrganizationEndpoints();
api.MapHealthcareEndpoints();
api.MapMessagingEndpoints();
api.MapAiEndpoints();
api.MapPlatformAdminEndpoints();
app.MapMetaWebhooks();
app.MapHub<InboxHub>(InboxHub.Path);

await app.RunAsync();
