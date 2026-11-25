using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence;

/// <summary>
/// Used only by `dotnet ef` to build the model and create migrations. Connects to nothing unless a
/// command needs a database (then set MSI_DESIGN_CONNECTION).
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("MSI_DESIGN_CONNECTION")
                               ?? "Host=127.0.0.1;Port=55432;Database=msi_assistant;Username=msi_dev;Password=msi_dev_password";
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history"))
            .UseSnakeCaseNamingConvention()
            .Options;
        return new AppDbContext(options, new NoTenant());
    }

    private sealed class NoTenant : ITenantContext
    {
        public Guid? OrganizationId => null;

        public OrganizationRole? Role => null;

        public void Set(Guid organizationId, OrganizationRole role) =>
            throw new NotSupportedException("Design-time context has no tenant.");
    }
}
