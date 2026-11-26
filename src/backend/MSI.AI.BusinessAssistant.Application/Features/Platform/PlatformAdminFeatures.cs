using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Application.Features.Healthcare;
using MSI.AI.BusinessAssistant.Domain.AiAgents;
using MSI.AI.BusinessAssistant.Domain.Messaging;
using MSI.AI.BusinessAssistant.Domain.Organizations;

// The search below runs inside EF Core queries: ToLower()/Contains() are translated to PostgreSQL lower()/LIKE.
// Culture-aware or StringComparison overloads have no SQL translation, so these analyzer rules do not apply here.
#pragma warning disable CA1304, CA1311, CA1862

namespace MSI.AI.BusinessAssistant.Application.Features.Platform;

public sealed record PlatformOrganizationDto(
    Guid Id, string Name, string Slug, string Industry, string Status, string VerificationStatus, DateTimeOffset CreatedAt,
    string? OwnerName, string? OwnerEmail, int Members, int ConnectedPages, bool AiEnabled, int AiRepliesThisMonth);

public sealed record PlatformMemberDto(string FullName, string Email, string Role, string Status);

public sealed record PlatformChannelDto(string Name, string Status, DateTimeOffset ConnectedAt);

public sealed record PlatformOrganizationDetailDto(
    PlatformOrganizationDto Organization, IReadOnlyList<PlatformMemberDto> Team, IReadOnlyList<PlatformChannelDto> Pages,
    int AiTestMessagesThisMonth, decimal AiCostUsdThisMonth, int Conversations, int Appointments);

public sealed record PlatformClientDto(Guid UserId, string FullName, string Email, IReadOnlyList<PlatformClientOrgDto> Organizations);

public sealed record PlatformClientOrgDto(Guid Id, string Name, string Role, string VerificationStatus);

public sealed record PlatformStatsDto(int Organizations, int Verified, int Unverified, int Submitted, int Rejected, int Users);

/// <summary>
/// Platform super admin views (ROADMAP Phase 10). Deliberately cross-tenant, so it bypasses the tenant filter — and
/// therefore returns only business-level summaries: names, owners, team, connected Pages, counts and usage.
/// Never message text, patient names or phone numbers. Access is checked by the endpoint filter
/// (platform admin flag + 2FA) before any of this runs; opening one business's detail is audited.
/// </summary>
public sealed class PlatformAdminHandlers(IAppDbContext db, AuditTrail audit, TimeProvider clock)
{
    private static readonly string[] Tenant = [QueryFilterNames.Tenant];
    private const int MaxRows = 200;

    public async Task<Result<PlatformStatsDto>> StatsAsync(CancellationToken ct)
    {
        var byStatus = await db.Organizations.GroupBy(o => o.VerificationStatus)
            .Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        int Count(VerificationStatus s) => byStatus.FirstOrDefault(x => x.Key == s)?.Count ?? 0;
        return new PlatformStatsDto(byStatus.Sum(x => x.Count), Count(VerificationStatus.Verified), Count(VerificationStatus.Unverified),
            Count(VerificationStatus.Submitted), Count(VerificationStatus.Rejected), await db.Users.CountAsync(ct));
    }

    /// <summary>All businesses, newest first; search matches the business name/slug or the owner's name/email.</summary>
    public async Task<Result<IReadOnlyList<PlatformOrganizationDto>>> OrganizationsAsync(string? search, string? verification,
        CancellationToken ct)
    {
        var owners = OwnersQuery();
        var query = from o in db.Organizations
                    join ow in owners on o.Id equals ow.OrganizationId into ownerRows
                    from ow in ownerRows.DefaultIfEmpty()
                    select new { o, OwnerName = ow == null ? null : ow.FullName, OwnerEmail = ow == null ? null : ow.Email };

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLowerInvariant();
            query = query.Where(x => x.o.Name.ToLower().Contains(s) || x.o.Slug.Contains(s)
                                     || (x.OwnerEmail != null && x.OwnerEmail.ToLower().Contains(s))
                                     || (x.OwnerName != null && x.OwnerName.ToLower().Contains(s)));
        }

        if (HealthcareText.Parse<VerificationStatus>(verification) is { } status)
        {
            query = query.Where(x => x.o.VerificationStatus == status);
        }

        var rows = await query.OrderByDescending(x => x.o.CreatedAt).Take(MaxRows).ToListAsync(ct);
        var ids = rows.Select(r => r.o.Id).ToList();
        var counts = await CountsAsync(ids, ct);
        return rows.Select(r => ToDto(r.o, r.OwnerName, r.OwnerEmail, counts)).ToList();
    }

    public async Task<Result<PlatformOrganizationDetailDto>> OrganizationAsync(Guid id, CancellationToken ct)
    {
        var org = await db.Organizations.SingleOrDefaultAsync(o => o.Id == id, ct);
        if (org is null)
        {
            return Error.NotFound();
        }

        var owner = await OwnersQuery().FirstOrDefaultAsync(o => o.OrganizationId == id, ct);
        var counts = await CountsAsync([id], ct);
        var team = await (from m in db.OrganizationMembers.IgnoreQueryFilters(Tenant).Where(m => m.OrganizationId == id)
                          join u in db.Users on m.UserId equals u.Id
                          orderby m.Role descending, u.FullName
                          select new { u.FullName, u.Email, m.Role, m.Status }).ToListAsync(ct);
        var pages = await db.ChannelConnections.IgnoreQueryFilters(Tenant)
            .Where(c => c.OrganizationId == id && c.Status != ChannelStatus.Disconnected)
            .Select(c => new PlatformChannelDto(c.DisplayName, c.Status == ChannelStatus.Active ? "active" : "token_invalid", c.CreatedAt))
            .ToListAsync(ct);
        var month = AiUsageMonthly.MonthOf(clock.GetUtcNow());
        var usage = await db.AiUsageMonthly.IgnoreQueryFilters(Tenant).SingleOrDefaultAsync(u => u.OrganizationId == id && u.Month == month, ct);
        var conversations = await db.Conversations.IgnoreQueryFilters(Tenant).CountAsync(c => c.OrganizationId == id, ct);
        var appointments = await db.Appointments.IgnoreQueryFilters(Tenant).CountAsync(a => a.OrganizationId == id, ct);

        audit.Record("platform_admin.organization_viewed", id, "organization", id);
        await db.SaveChangesAsync(ct);

        return new PlatformOrganizationDetailDto(
            ToDto(org, owner?.FullName, owner?.Email, counts),
            [.. team.Select(t => new PlatformMemberDto(t.FullName, t.Email, HealthcareText.Snake(t.Role), HealthcareText.Snake(t.Status)))],
            pages, usage?.TestMessages ?? 0, usage?.CostUsd ?? 0m, conversations, appointments);
    }

    /// <summary>Clients (user accounts) and the businesses each one belongs to — "which client has which clinics".</summary>
    public async Task<Result<IReadOnlyList<PlatformClientDto>>> ClientsAsync(string? search, CancellationToken ct)
    {
        var users = db.Users;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLowerInvariant();
            users = users.Where(u => u.Email.ToLower().Contains(s) || u.FullName.ToLower().Contains(s));
        }

        var page = await users.OrderBy(u => u.Email).Take(MaxRows).ToListAsync(ct);
        var ids = page.Select(u => u.Id).ToList();
        var memberships = await (from m in db.OrganizationMembers.IgnoreQueryFilters(Tenant)
                                 where ids.Contains(m.UserId) && m.Status == MemberStatus.Active
                                 join o in db.Organizations on m.OrganizationId equals o.Id
                                 select new { m.UserId, o.Id, o.Name, m.Role, o.VerificationStatus }).ToListAsync(ct);
        return page.Select(u => new PlatformClientDto(u.Id, u.FullName, u.Email,
            [.. memberships.Where(m => m.UserId == u.Id).OrderBy(m => m.Name)
                .Select(m => new PlatformClientOrgDto(m.Id, m.Name, HealthcareText.Snake(m.Role), HealthcareText.Snake(m.VerificationStatus)))])).ToList();
    }

    private IQueryable<OwnerRow> OwnersQuery() =>
        from m in db.OrganizationMembers.IgnoreQueryFilters(Tenant)
        where m.Role == OrganizationRole.Owner && m.Status == MemberStatus.Active
        join u in db.Users on m.UserId equals u.Id
        select new OwnerRow { OrganizationId = m.OrganizationId, FullName = u.FullName, Email = u.Email };

    private async Task<Counts> CountsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var month = AiUsageMonthly.MonthOf(clock.GetUtcNow());
        var members = await db.OrganizationMembers.IgnoreQueryFilters(Tenant)
            .Where(m => ids.Contains(m.OrganizationId) && m.Status == MemberStatus.Active)
            .GroupBy(m => m.OrganizationId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var pages = await db.ChannelConnections.IgnoreQueryFilters(Tenant)
            .Where(c => ids.Contains(c.OrganizationId) && c.Status != ChannelStatus.Disconnected)
            .GroupBy(c => c.OrganizationId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var replies = await db.AiUsageMonthly.IgnoreQueryFilters(Tenant)
            .Where(u => ids.Contains(u.OrganizationId) && u.Month == month)
            .ToDictionaryAsync(u => u.OrganizationId, u => u.Replies, ct);
        var aiOn = await db.AiAgents.IgnoreQueryFilters(Tenant)
            .Where(a => ids.Contains(a.OrganizationId) && a.IsEnabled).Select(a => a.OrganizationId).ToListAsync(ct);
        return new Counts(members, pages, replies, [.. aiOn]);
    }

    private static PlatformOrganizationDto ToDto(Organization o, string? ownerName, string? ownerEmail, Counts c) => new(
        o.Id, o.Name, o.Slug, HealthcareText.Snake(o.Industry), HealthcareText.Snake(o.Status), HealthcareText.Snake(o.VerificationStatus),
        o.CreatedAt, ownerName, ownerEmail, c.Members.GetValueOrDefault(o.Id), c.Pages.GetValueOrDefault(o.Id), c.AiOn.Contains(o.Id),
        c.Replies.GetValueOrDefault(o.Id));

    private sealed record Counts(Dictionary<Guid, int> Members, Dictionary<Guid, int> Pages, Dictionary<Guid, int> Replies, HashSet<Guid> AiOn);

    private sealed class OwnerRow
    {
        public required Guid OrganizationId { get; init; }
        public required string FullName { get; init; }
        public required string Email { get; init; }
    }
}
