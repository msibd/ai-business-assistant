using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using MSI.AI.BusinessAssistant.Application.Abstractions;

namespace MSI.AI.BusinessAssistant.Infrastructure;

public sealed class AppOptions
{
    public const string SectionName = "App";

    /// <summary>Public URL of the Next.js frontend, used in email links (e.g. https://app.example.com).</summary>
    [Required, Url]
    public string FrontendBaseUrl { get; set; } = string.Empty;
}

internal sealed class AppLinks(IOptions<AppOptions> options) : IAppLinks
{
    public Uri VerifyEmail(Guid userId, string token) =>
        Build("/verify-email", $"userId={userId}&token={Uri.EscapeDataString(token)}");

    public Uri ResetPassword(string email, string token) =>
        Build("/reset-password", $"email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(token)}");

    public Uri AcceptInvitation(string token) => Build("/invite", $"token={Uri.EscapeDataString(token)}");

    private Uri Build(string path, string query) =>
        new UriBuilder(options.Value.FrontendBaseUrl) { Path = path, Query = query }.Uri;
}
