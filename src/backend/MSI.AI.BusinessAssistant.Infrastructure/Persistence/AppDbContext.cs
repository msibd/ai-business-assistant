using System.Reflection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Domain.Auditing;
using MSI.AI.BusinessAssistant.Domain.Common;
using MSI.AI.BusinessAssistant.Domain.Healthcare;
using MSI.AI.BusinessAssistant.Domain.Messaging;
using MSI.AI.BusinessAssistant.Domain.Platform;
using MSI.AI.BusinessAssistant.Domain.Organizations;
using MSI.AI.BusinessAssistant.Infrastructure.Identity;

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence;

/// <summary>
/// The single EF Core context of the modular monolith (docs/DATABASE.md).
/// Uses <see cref="IdentityUserContext{TUser,TKey}"/>: no Identity role tables, because tenant roles live on memberships.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant)
    : IdentityUserContext<ApplicationUser, Guid>(options), IAppDbContext, IDataProtectionKeyContext
{
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OrganizationMember> OrganizationMembers => Set<OrganizationMember>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<ClinicLocation> ClinicLocations => Set<ClinicLocation>();
    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<ClinicService> ClinicServices => Set<ClinicService>();
    public DbSet<DoctorSchedule> DoctorSchedules => Set<DoctorSchedule>();
    public DbSet<ScheduleOverride> ScheduleOverrides => Set<ScheduleOverride>();
    public DbSet<AppointmentSession> AppointmentSessions => Set<AppointmentSession>();
    public DbSet<Appointment> Appointments => Set<Appointment>();

    public DbSet<ChannelConnection> ChannelConnections => Set<ChannelConnection>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerChannelIdentity> CustomerChannelIdentities => Set<CustomerChannelIdentity>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<InboundWebhookEvent> InboundWebhookEvents => Set<InboundWebhookEvent>();
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<MSI.AI.BusinessAssistant.Domain.AiAgents.AiAgent> AiAgents => Set<MSI.AI.BusinessAssistant.Domain.AiAgents.AiAgent>();
    public DbSet<MSI.AI.BusinessAssistant.Domain.AiAgents.AiRun> AiRuns => Set<MSI.AI.BusinessAssistant.Domain.AiAgents.AiRun>();
    public DbSet<MSI.AI.BusinessAssistant.Domain.AiAgents.AiUsageMonthly> AiUsageMonthly => Set<MSI.AI.BusinessAssistant.Domain.AiAgents.AiUsageMonthly>();

    IQueryable<UserSummary> IAppDbContext.Users =>
        Users.AsNoTracking().Select(u => new UserSummary { Id = u.Id, Email = u.Email!, FullName = u.FullName });

    /// <summary>Read by the tenant query filter at query execution time (parameterized by EF Core).</summary>
    private Guid? CurrentOrganizationId => tenant.OrganizationId;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);

        builder.HasPostgresExtension("vector");
        builder.HasPostgresExtension("pg_trgm");
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        foreach (var entityType in builder.Model.GetEntityTypes()
                     .Where(t => typeof(ITenantOwned).IsAssignableFrom(t.ClrType)))
        {
            ApplyTenantFilterMethod.MakeGenericMethod(entityType.ClrType).Invoke(this, [builder]);
        }
    }

    private static readonly MethodInfo ApplyTenantFilterMethod =
        typeof(AppDbContext).GetMethod(nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private void ApplyTenantFilter<T>(ModelBuilder builder) where T : class, ITenantOwned =>
        builder.Entity<T>().HasQueryFilter(QueryFilterNames.Tenant, e => e.OrganizationId == CurrentOrganizationId);
}
