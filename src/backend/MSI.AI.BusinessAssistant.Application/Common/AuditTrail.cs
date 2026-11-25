using System.Text.Json;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.Auditing;

namespace MSI.AI.BusinessAssistant.Application.Common;

/// <summary>
/// Adds audit records to the current unit of work, filling actor and request details in one place.
/// The record is saved together with the business change (same SaveChanges), so they cannot drift apart.
/// </summary>
public sealed class AuditTrail(IAppDbContext db, ICurrentUser currentUser, TimeProvider clock)
{
    public void Record(string action, Guid? organizationId, string? entityType = null, Guid? entityId = null,
        object? data = null, Guid? actorUserId = null)
    {
        var actor = actorUserId ?? currentUser.UserId;
        db.AuditLogs.Add(AuditLog.Record(
            action,
            actor is null ? AuditActorType.System : AuditActorType.User,
            actor,
            organizationId,
            entityType,
            entityId,
            currentUser.IpAddress,
            currentUser.UserAgent,
            currentUser.CorrelationId,
            data is null ? null : JsonSerializer.Serialize(data),
            clock.GetUtcNow()));
    }
}

public static class AuditActions
{
    public const string UserRegistered = "user.registered";
    public const string UserEmailConfirmed = "user.email_confirmed";
    public const string UserSignedIn = "user.signed_in";
    public const string UserSignInFailed = "user.sign_in_failed";
    public const string UserLockedOut = "user.locked_out";
    public const string UserSignedOut = "user.signed_out";
    public const string UserPasswordResetRequested = "user.password_reset_requested";
    public const string UserPasswordReset = "user.password_reset";
    public const string OrganizationCreated = "organization.created";
    public const string OrganizationUpdated = "organization.updated";
    public const string OwnershipTransferred = "organization.ownership_transferred";
    public const string MemberRoleChanged = "member.role_changed";
    public const string MemberRemoved = "member.removed";
    public const string MemberLeft = "member.left";
    public const string MemberJoined = "member.joined";
    public const string InvitationCreated = "invitation.created";
    public const string InvitationRevoked = "invitation.revoked";
    public const string TwoFactorEnabled = "user.two_factor_enabled";
    public const string TwoFactorDisabled = "user.two_factor_disabled";
    public const string TwoFactorFailed = "user.two_factor_failed";
    public const string RecoveryCodeUsed = "user.recovery_code_used";
}
