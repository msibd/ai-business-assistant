namespace MSI.AI.BusinessAssistant.Api.Infrastructure;

/// <summary>
/// Networks of the trusted reverse proxy (Nginx). Only requests coming from these networks
/// may set X-Forwarded-For / X-Forwarded-Proto. Bound from "ReverseProxy".
/// </summary>
internal sealed class ReverseProxyOptions
{
    public const string SectionName = "ReverseProxy";

    /// <summary>CIDR ranges, e.g. the Docker network "172.20.0.0/16".</summary>
    public string[] KnownNetworks { get; set; } = [];
}
