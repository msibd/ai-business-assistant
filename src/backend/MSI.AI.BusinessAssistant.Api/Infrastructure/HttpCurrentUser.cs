using System.Diagnostics;
using System.Security.Claims;
using MSI.AI.BusinessAssistant.Application.Abstractions;

namespace MSI.AI.BusinessAssistant.Api.Infrastructure;

/// <summary>Reads the caller from the current HTTP request (cookie-authenticated principal).</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private HttpContext? Context => accessor.HttpContext;

    public Guid? UserId =>
        Guid.TryParse(Context?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public string? IpAddress => Context?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent => Context?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;

    public string? CorrelationId => Activity.Current?.TraceId.ToString() ?? Context?.TraceIdentifier;
}
