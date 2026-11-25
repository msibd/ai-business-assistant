using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Application.Features.Organizations;

public sealed record CreateInvitationRequest(string Email, string Role);

public sealed record AcceptInvitationRequest(string Token);

public sealed record InvitationDto(Guid Id, string Email, string Role, DateTimeOffset ExpiresAt, DateTimeOffset CreatedAt);

public sealed record AcceptedInvitationDto(Guid OrganizationId, string Slug, string Role);

public sealed class CreateInvitationRequestValidator : AbstractValidator<CreateInvitationRequest>
{
    public CreateInvitationRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(256).EmailAddress();
        RuleFor(x => x.Role).Must(r => r is "admin" or "agent" or "viewer")
            .WithMessage("Role must be 'admin', 'agent' or 'viewer'.");
    }
}

public sealed class AcceptInvitationRequestValidator : AbstractValidator<AcceptInvitationRequest>
{
    public AcceptInvitationRequestValidator() => RuleFor(x => x.Token).NotEmpty().MaximumLength(200);
}

internal static class InvitationTokens
{
    /// <summary>256-bit random token, URL-safe.</summary>
    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}

/// <summary>
/// Invites a person by email. Admins may invite Agents and Viewers; only the Owner may invite Admins.
/// Sends the raw token by email and stores only its hash.
/// </summary>
public sealed class CreateInvitationHandler(
    IAppDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    IIdentityService identity,
    IEmailSender email,
    IAppLinks links,
    AuditTrail audit,
    TimeProvider clock)
{
    public async Task<Result<InvitationDto>> HandleAsync(CreateInvitationRequest request, CancellationToken ct)
    {
        var role = RoleText.Parse(request.Role)!.Value;
        if (role == OrganizationRole.Admin && tenant.Role != OrganizationRole.Owner)
        {
            return Error.Forbidden("owner_required", "Only the owner can invite admins.");
        }

        var normalizedEmail = identity.NormalizeEmail(request.Email);
        if (await identity.FindByEmailAsync(request.Email, ct) is { } existingUser
            && await db.OrganizationMembers.AnyAsync(m => m.UserId == existingUser.Id, ct))
        {
            return Error.Conflict("already_member", "This person is already a member.", "email");
        }

        var now = clock.GetUtcNow();
        var open = await db.Invitations
            .Where(i => i.NormalizedEmail == normalizedEmail && i.AcceptedAt == null && i.RevokedAt == null)
            .ToListAsync(ct);
        if (open.Any(i => i.IsPending(now)))
        {
            return Error.Conflict("invitation_pending", "An invitation for this email is already pending.", "email");
        }

        open.ForEach(i => i.Revoke(now)); // expired leftovers would block the unique "open invitation" index

        var token = InvitationTokens.NewToken();
        var invitation = Invitation.Create(tenant.OrganizationId!.Value, normalizedEmail, role,
            InvitationTokens.Hash(token), currentUser.UserId!.Value, now);
        db.Invitations.Add(invitation);
        audit.Record(AuditActions.InvitationCreated, invitation.OrganizationId, "invitation", invitation.Id,
            new { email = normalizedEmail, role = role.ToText() });
        await db.SaveChangesAsync(ct);

        var organization = await db.Organizations.SingleAsync(o => o.Id == invitation.OrganizationId, ct);
        var inviter = await identity.FindByIdAsync(currentUser.UserId!.Value, ct);
        await email.SendAsync(OrganizationEmails.Invitation(request.Email, organization.Locale, organization.Name,
            inviter?.FullName ?? string.Empty, role, links.AcceptInvitation(token)), ct);

        return new InvitationDto(invitation.Id, normalizedEmail.ToLowerInvariant(), role.ToText(), invitation.ExpiresAt, invitation.CreatedAt);
    }
}

public sealed class ListInvitationsHandler(IAppDbContext db, TimeProvider clock)
{
    public async Task<Result<IReadOnlyList<InvitationDto>>> HandleAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var pending = await db.Invitations
            .Where(i => i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(ct);
        return pending.Select(i => new InvitationDto(i.Id, i.NormalizedEmail.ToLowerInvariant(), i.Role.ToText(), i.ExpiresAt, i.CreatedAt)).ToList();
    }
}

public sealed class RevokeInvitationHandler(IAppDbContext db, AuditTrail audit, TimeProvider clock)
{
    public async Task<Result> HandleAsync(Guid invitationId, CancellationToken ct)
    {
        var invitation = await db.Invitations.SingleOrDefaultAsync(i => i.Id == invitationId, ct);
        if (invitation is null)
        {
            return Error.NotFound();
        }

        invitation.Revoke(clock.GetUtcNow());
        audit.Record(AuditActions.InvitationRevoked, invitation.OrganizationId, "invitation", invitation.Id);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>
/// Accepts an invitation for the signed-in user. The invitation is found by token hash across tenants
/// (the user is not a member yet), so this handler bypasses the tenant filter. The signed-in account's
/// email must match the invited email, so a forwarded or leaked link cannot be used by someone else.
/// </summary>
public sealed class AcceptInvitationHandler(
    IAppDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    IIdentityService identity,
    AuditTrail audit,
    TimeProvider clock)
{
    private static readonly Error Invalid =
        Error.Validation("invalid_invitation", "This invitation is invalid, expired or already used.", "token");

    public async Task<Result<AcceptedInvitationDto>> HandleAsync(AcceptInvitationRequest request, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId || await identity.FindByIdAsync(userId, ct) is not { } user)
        {
            return Error.Unauthorized("not_authenticated", "Please sign in.");
        }

        var hash = InvitationTokens.Hash(request.Token);
        var invitation = await db.Invitations
            .IgnoreQueryFilters([QueryFilterNames.Tenant])
            .SingleOrDefaultAsync(i => i.TokenHash == hash, ct);
        var now = clock.GetUtcNow();
        if (invitation is null || !invitation.IsPending(now))
        {
            return Invalid;
        }

        if (identity.NormalizeEmail(user.Email) != invitation.NormalizedEmail)
        {
            return Error.Forbidden("invitation_email_mismatch",
                "This invitation was sent to a different email address. Sign in with that account.");
        }

        var organization = await db.Organizations.SingleAsync(o => o.Id == invitation.OrganizationId, ct);
        if (!organization.IsActive)
        {
            return Error.Forbidden("organization_suspended", "This organization is not active.");
        }

        // The user is joining this tenant: enter it with the invited role so the write guard accepts the rows.
        tenant.Set(invitation.OrganizationId, invitation.Role);

        var existing = await db.OrganizationMembers.SingleOrDefaultAsync(m => m.UserId == userId, ct);
        var role = existing?.Role ?? invitation.Role;
        if (existing is null)
        {
            var member = OrganizationMember.Create(invitation.OrganizationId, userId, invitation.Role, now);
            db.OrganizationMembers.Add(member);
            audit.Record(AuditActions.MemberJoined, invitation.OrganizationId, "member", member.Id,
                new { invitationId = invitation.Id, role = invitation.Role.ToText() });
        }

        invitation.Accept(now);
        await db.SaveChangesAsync(ct);
        return new AcceptedInvitationDto(organization.Id, organization.Slug, role.ToText());
    }
}

internal static class OrganizationEmails
{
    public static EmailMessage Invitation(string to, string locale, string organizationName, string inviterName,
        OrganizationRole role, Uri link) => locale == "en"
        ? new EmailMessage(to, $"You're invited to join {organizationName}",
            $"Hello,\n\n{inviterName} invited you to join {organizationName} as {role.ToText()}.\n\n" +
            $"Accept the invitation (valid for 7 days):\n{link}\n\nIf you don't know them, ignore this email.")
        : new EmailMessage(to, $"{organizationName}-এ যোগ দেওয়ার আমন্ত্রণ",
            $"আসসালামু আলাইকুম,\n\n{inviterName} আপনাকে {organizationName}-এ ({role.ToText()}) যোগ দিতে আমন্ত্রণ জানিয়েছেন।\n\n" +
            $"আমন্ত্রণ গ্রহণ করুন (৭ দিন বৈধ):\n{link}\n\nআপনি তাঁকে না চিনলে এই ইমেইলটি উপেক্ষা করুন।");
}
