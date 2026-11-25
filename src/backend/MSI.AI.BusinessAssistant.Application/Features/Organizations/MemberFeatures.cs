using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Application.Features.Organizations;

// All handlers here run after TenantAccess (tenant context set, caller role known).

public sealed record MemberDto(Guid Id, Guid UserId, string Email, string FullName, string Role, string Status, DateTimeOffset JoinedAt);

public sealed record ChangeMemberRoleRequest(string Role);

public sealed record TransferOwnershipRequest(Guid MemberId);

internal static class RoleText
{
    public static string ToText(this OrganizationRole role) => role.ToString().ToLowerInvariant();

    public static OrganizationRole? Parse(string? value) => value switch
    {
        "viewer" => OrganizationRole.Viewer,
        "agent" => OrganizationRole.Agent,
        "admin" => OrganizationRole.Admin,
        "owner" => OrganizationRole.Owner,
        _ => null,
    };
}

public sealed class ChangeMemberRoleRequestValidator : AbstractValidator<ChangeMemberRoleRequest>
{
    public ChangeMemberRoleRequestValidator() =>
        RuleFor(x => x.Role).Must(r => r is "admin" or "agent" or "viewer")
            .WithMessage("Role must be 'admin', 'agent' or 'viewer'. Ownership is transferred separately.");
}

public sealed class TransferOwnershipRequestValidator : AbstractValidator<TransferOwnershipRequest>
{
    public TransferOwnershipRequestValidator() => RuleFor(x => x.MemberId).NotEmpty();
}

public sealed class ListMembersHandler(IAppDbContext db)
{
    public async Task<Result<IReadOnlyList<MemberDto>>> HandleAsync(CancellationToken ct)
    {
        var rows = await db.OrganizationMembers
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { m.Id, m.UserId, u.Email, u.FullName, m.Role, m.Status, m.CreatedAt })
            .OrderByDescending(x => x.Role).ThenBy(x => x.FullName)
            .ToListAsync(ct);

        return rows.Select(r => new MemberDto(r.Id, r.UserId, r.Email, r.FullName, r.Role.ToText(),
            r.Status.ToString().ToLowerInvariant(), r.CreatedAt)).ToList();
    }
}

/// <summary>Only the Owner changes roles. The owner's own role changes only through ownership transfer.</summary>
public sealed class ChangeMemberRoleHandler(IAppDbContext db, ITenantContext tenant, AuditTrail audit, TimeProvider clock)
{
    public async Task<Result<MemberDto>> HandleAsync(Guid memberId, ChangeMemberRoleRequest request, CancellationToken ct)
    {
        if (tenant.Role != OrganizationRole.Owner)
        {
            return Error.Forbidden();
        }

        var member = await db.OrganizationMembers.SingleOrDefaultAsync(m => m.Id == memberId, ct);
        if (member is null)
        {
            return Error.NotFound();
        }

        if (member.Role == OrganizationRole.Owner)
        {
            return Error.Conflict("owner_role_fixed", "Transfer ownership to change the owner's role.");
        }

        var newRole = RoleText.Parse(request.Role)!.Value;
        var oldRole = member.Role;
        member.ChangeRole(newRole, clock.GetUtcNow());
        audit.Record(AuditActions.MemberRoleChanged, member.OrganizationId, "member", member.Id,
            new { userId = member.UserId, from = oldRole.ToText(), to = newRole.ToText() });
        await db.SaveChangesAsync(ct);

        var user = await db.Users.SingleAsync(u => u.Id == member.UserId, ct);
        return new MemberDto(member.Id, member.UserId, user.Email, user.FullName, member.Role.ToText(),
            member.Status.ToString().ToLowerInvariant(), member.CreatedAt);
    }
}

/// <summary>
/// Removes a member. Anyone except the owner may leave; the Owner may remove anyone else;
/// an Admin may remove Agents and Viewers. The owner must transfer ownership before leaving.
/// </summary>
public sealed class RemoveMemberHandler(IAppDbContext db, ITenantContext tenant, ICurrentUser currentUser, AuditTrail audit)
{
    public async Task<Result> HandleAsync(Guid memberId, CancellationToken ct)
    {
        var member = await db.OrganizationMembers.SingleOrDefaultAsync(m => m.Id == memberId, ct);
        if (member is null)
        {
            return Error.NotFound();
        }

        var isSelf = member.UserId == currentUser.UserId;
        if (member.Role == OrganizationRole.Owner)
        {
            return Error.Conflict("owner_cannot_be_removed", "Transfer ownership before the owner can leave.");
        }

        var callerRole = tenant.Role!.Value;
        var allowed = isSelf
                      || callerRole == OrganizationRole.Owner
                      || (callerRole == OrganizationRole.Admin && member.Role < OrganizationRole.Admin);
        if (!allowed)
        {
            return Error.Forbidden();
        }

        db.OrganizationMembers.Remove(member);
        audit.Record(isSelf ? AuditActions.MemberLeft : AuditActions.MemberRemoved, member.OrganizationId, "member",
            member.Id, new { userId = member.UserId, role = member.Role.ToText() });
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed class TransferOwnershipHandler(IAppDbContext db, ITenantContext tenant, ICurrentUser currentUser,
    AuditTrail audit, TimeProvider clock)
{
    public async Task<Result> HandleAsync(TransferOwnershipRequest request, CancellationToken ct)
    {
        if (tenant.Role != OrganizationRole.Owner)
        {
            return Error.Forbidden();
        }

        var owner = await db.OrganizationMembers.SingleAsync(m => m.UserId == currentUser.UserId, ct);
        var target = await db.OrganizationMembers.SingleOrDefaultAsync(m => m.Id == request.MemberId, ct);
        if (target is null)
        {
            return Error.NotFound();
        }

        if (target.Id == owner.Id || !target.IsActive)
        {
            return Error.Validation("invalid_target", "Choose another active member.", "memberId");
        }

        OrganizationMember.TransferOwnership(owner, target, clock.GetUtcNow());
        audit.Record(AuditActions.OwnershipTransferred, owner.OrganizationId, "organization", owner.OrganizationId,
            new { fromUserId = owner.UserId, toUserId = target.UserId });
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
