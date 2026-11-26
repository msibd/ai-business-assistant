using System.Reflection;
using MSI.AI.BusinessAssistant.Application;
using MSI.AI.BusinessAssistant.Domain;

namespace MSI.AI.BusinessAssistant.UnitTests.Architecture;

/// <summary>
/// Enforces the Clean Architecture dependency rule (docs/ARCHITECTURE.md §3):
/// Api → Application → Domain; Infrastructure → Application/Domain.
/// Application may use EF Core abstractions (DbSet/LINQ) but never the PostgreSQL provider or ASP.NET Core.
/// </summary>
public sealed class LayerDependencyTests
{
    private const string Prefix = "MSI.AI.BusinessAssistant.";

    private static readonly Assembly Domain = typeof(DomainAssembly).Assembly;
    private static readonly Assembly Application = typeof(ApplicationAssembly).Assembly;
    private static readonly Assembly Infrastructure = typeof(MSI.AI.BusinessAssistant.Infrastructure.DependencyInjection).Assembly;

    private static string[] ReferencedNames(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty)];

    [Fact]
    public void Domain_does_not_depend_on_any_other_project_or_framework_library()
    {
        var references = ReferencedNames(Domain);

        Assert.DoesNotContain(references, name => name.StartsWith(Prefix, StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    [Fact]
    public void Application_does_not_depend_on_Infrastructure_Api_database_provider_or_AspNetCore()
    {
        var references = ReferencedNames(Application);

        Assert.DoesNotContain(Prefix + "Infrastructure", references);
        Assert.DoesNotContain(Prefix + "Api", references);
        Assert.DoesNotContain(references, name => name.StartsWith("Npgsql", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_Api()
    {
        Assert.DoesNotContain(Prefix + "Api", ReferencedNames(Infrastructure));
    }

    [Fact]
    public void Tenant_query_filter_bypass_is_used_only_in_allowed_features()
    {
        // IgnoreQueryFilters is allowed only where rows are restricted by the current user id
        // (membership resolution, /me). Add platform-admin features here when they exist, and audit them.
        // ChannelHandlers / MessengerEventProcessor: a Page id must map to exactly one business across tenants.
        // PlatformAdminHandlers: super admin summaries across businesses (endpoint requires platform admin + 2FA).
        var allowed = new[]
        {
            "TenantAccess", "GetMeHandler", "AcceptInvitationHandler", "ChannelHandlers", "MessengerEventProcessor",
            "PlatformAdminHandlers",
        };
        var sourceRoot = FindRepoRoot();
        var offenders = Directory.EnumerateFiles(Path.Combine(sourceRoot, "src", "backend"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("IgnoreQueryFilters", StringComparison.Ordinal))
            .Where(f =>
            {
                var text = File.ReadAllText(f);
                return !allowed.Any(a => text.Contains($"class {a}", StringComparison.Ordinal));
            })
            .Select(Path.GetFileName)
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void All_projects_target_net10()
    {
        foreach (var assembly in new[] { Domain, Application, Infrastructure })
        {
            var framework = assembly.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>();
            Assert.Equal(".NETCoreApp,Version=v10.0", framework?.FrameworkName);
        }
    }

    /// <summary>
    /// Starts from this source file's folder (compile-time path), so it also works when the build output lives
    /// outside the repository (e.g. <c>--artifacts-path</c> while the API is running and locks bin/).
    /// </summary>
    private static string FindRepoRoot([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(sourceFile) is { Length: > 0 } d && Directory.Exists(d) ? d : AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MSI.AI.BusinessAssistant.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
