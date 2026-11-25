using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.Infrastructure.Identity;

/// <summary>
/// Identity stores the TOTP authenticator key and recovery codes in user_tokens as plain text by default.
/// This store encrypts those values with the Data Protection API before they reach the database.
/// (Full protection also requires the Data Protection key ring itself to be encrypted at rest — see SECURITY.md.)
/// </summary>
internal sealed class ProtectedUserStore(AppDbContext context, IDataProtectionProvider dataProtection, IdentityErrorDescriber? describer = null)
    : UserOnlyStore<ApplicationUser, AppDbContext, Guid>(context, describer)
{
    private const string Prefix = "dp1:";

    private readonly IDataProtector _protector = dataProtection.CreateProtector("Identity.UserTokens.v1");

    public override Task SetTokenAsync(ApplicationUser user, string loginProvider, string name, string? value,
        CancellationToken cancellationToken) =>
        base.SetTokenAsync(user, loginProvider, name, value is null ? null : Prefix + _protector.Protect(value), cancellationToken);

    public override async Task<string?> GetTokenAsync(ApplicationUser user, string loginProvider, string name,
        CancellationToken cancellationToken)
    {
        var stored = await base.GetTokenAsync(user, loginProvider, name, cancellationToken);
        if (stored is null || !stored.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return stored;
        }

        try
        {
            return _protector.Unprotect(stored[Prefix.Length..]);
        }
        catch (CryptographicException)
        {
            // Key ring lost or value tampered with: treat as missing (user must set up 2FA again).
            return null;
        }
    }
}
