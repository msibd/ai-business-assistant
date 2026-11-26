using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Domain.AiAgents;
using MSI.AI.BusinessAssistant.Domain.Auditing;
using MSI.AI.BusinessAssistant.Domain.Healthcare;
using MSI.AI.BusinessAssistant.Domain.Messaging;
using MSI.AI.BusinessAssistant.Domain.Platform;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Application.Abstractions;

/// <summary>The application's view of the database. Tenant-owned sets are filtered by <see cref="ITenantContext"/>.</summary>
public interface IAppDbContext
{
    DbSet<Organization> Organizations { get; }
    DbSet<OrganizationMember> OrganizationMembers { get; }
    DbSet<Invitation> Invitations { get; }
    DbSet<AuditLog> AuditLogs { get; }

    DbSet<ClinicLocation> ClinicLocations { get; }
    DbSet<Doctor> Doctors { get; }
    DbSet<ClinicService> ClinicServices { get; }
    DbSet<DoctorSchedule> DoctorSchedules { get; }
    DbSet<ScheduleOverride> ScheduleOverrides { get; }
    DbSet<AppointmentSession> AppointmentSessions { get; }
    DbSet<Appointment> Appointments { get; }

    DbSet<ChannelConnection> ChannelConnections { get; }
    DbSet<Customer> Customers { get; }
    DbSet<CustomerChannelIdentity> CustomerChannelIdentities { get; }
    DbSet<Conversation> Conversations { get; }
    DbSet<Message> Messages { get; }
    DbSet<InboundWebhookEvent> InboundWebhookEvents { get; }
    DbSet<Job> Jobs { get; }

    DbSet<AiAgent> AiAgents { get; }
    DbSet<AiRun> AiRuns { get; }
    DbSet<AiUsageMonthly> AiUsageMonthly { get; }

    /// <summary>Read-only projection of user accounts (the Identity user lives in Infrastructure).</summary>
    IQueryable<UserSummary> Users { get; }

    /// <summary>Transactions for multi-step writes (e.g. reserve a serial + insert the appointment).</summary>
    Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade Database { get; }

    Microsoft.EntityFrameworkCore.ChangeTracking.ChangeTracker ChangeTracker { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Atomic serial-number operations on appointment_sessions (one SQL statement each, inside the caller's
/// transaction). Implemented with raw SQL in Infrastructure; see DATABASE.md §5.7.
/// </summary>
public interface ISerialAllocator
{
    /// <summary>Reserves the next serial if the session is open and has a free seat; null otherwise.</summary>
    Task<int?> TryReserveAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>Frees one seat (serial numbers are never reused).</summary>
    Task ReleaseAsync(Guid sessionId, CancellationToken cancellationToken);
}

/// <summary>Uses init properties (not a positional record) so EF Core can translate joins/filters on it.</summary>
public sealed record UserSummary
{
    public required Guid Id { get; init; }
    public required string Email { get; init; }
    public required string FullName { get; init; }
}

/// <summary>
/// The organization the current request or job acts for. Set only after membership was verified
/// (or by a handler that is creating/joining that organization). Never set from client input directly.
/// </summary>
public interface ITenantContext
{
    Guid? OrganizationId { get; }

    OrganizationRole? Role { get; }

    void Set(Guid organizationId, OrganizationRole role);
}

/// <summary>Who is calling, from where. Implemented from the HTTP request.</summary>
public interface ICurrentUser
{
    Guid? UserId { get; }

    string? IpAddress { get; }

    string? UserAgent { get; }

    string? CorrelationId { get; }
}

public sealed record UserIdentity(
    Guid Id, string Email, string FullName, bool EmailConfirmed, string Locale, bool TwoFactorEnabled = false,
    bool IsPlatformAdmin = false);

public enum PasswordCheckResult
{
    Succeeded,
    Failed,
    LockedOut,
}

public enum TwoFactorCheckResult
{
    Succeeded,
    Failed,
    LockedOut,
    NoPendingSignIn,
}

public sealed record AuthenticatorSetup(string SharedKey, string AuthenticatorUri);

/// <summary>ASP.NET Core Identity operations. Tokens returned here are already URL-safe.</summary>
public interface IIdentityService
{
    Task<Result<Guid>> CreateUserAsync(string fullName, string email, string password, string locale,
        CancellationToken cancellationToken);

    Task<UserIdentity?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    Task<UserIdentity?> FindByIdAsync(Guid userId, CancellationToken cancellationToken);

    Task<string> CreateEmailConfirmationTokenAsync(Guid userId, CancellationToken cancellationToken);

    Task<bool> ConfirmEmailAsync(Guid userId, string token, CancellationToken cancellationToken);

    Task<PasswordCheckResult> CheckPasswordAsync(Guid userId, string password, CancellationToken cancellationToken);

    Task SignInAsync(Guid userId, CancellationToken cancellationToken);

    Task SignOutAsync();

    Task<string> CreatePasswordResetTokenAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result> ResetPasswordAsync(Guid userId, string token, string newPassword, CancellationToken cancellationToken);

    /// <summary>Normalizes an email the same way Identity does (for invitation matching).</summary>
    string NormalizeEmail(string email);

    // ----- Two-factor (TOTP) -----

    /// <summary>Creates a fresh authenticator key (replacing any unconfirmed one) and returns it with an otpauth:// URI.</summary>
    Task<AuthenticatorSetup> ResetAuthenticatorAsync(Guid userId, CancellationToken cancellationToken);

    Task<bool> VerifyAuthenticatorCodeAsync(Guid userId, string code, CancellationToken cancellationToken);

    /// <summary>Enables 2FA and returns new single-use recovery codes.</summary>
    Task<IReadOnlyList<string>> EnableTwoFactorAsync(Guid userId, CancellationToken cancellationToken);

    Task DisableTwoFactorAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>After a correct password: records a pending two-factor sign-in (short-lived HttpOnly cookie).</summary>
    Task BeginTwoFactorSignInAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Completes a pending two-factor sign-in with a TOTP or recovery code.</summary>
    Task<(TwoFactorCheckResult Result, Guid? UserId)> CompleteTwoFactorSignInAsync(string code, bool isRecoveryCode,
        CancellationToken cancellationToken);
}

public sealed record EmailMessage(string To, string Subject, string TextBody);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>Builds links into the frontend for emails.</summary>
public interface IAppLinks
{
    Uri VerifyEmail(Guid userId, string token);

    Uri ResetPassword(string email, string token);

    Uri AcceptInvitation(string token);
}
