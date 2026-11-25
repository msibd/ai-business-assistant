using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.Healthcare;

namespace MSI.AI.BusinessAssistant.Application.Features.Healthcare;

/// <summary>"Today" and "now" in the clinic's own time zone (sessions are local dates and times).</summary>
public sealed class ClinicClock(IAppDbContext db, ITenantContext tenant, TimeProvider clock)
{
    public async Task<DateTime> LocalNowAsync(CancellationToken ct)
    {
        var timezone = await db.Organizations.Where(o => o.Id == tenant.OrganizationId)
            .Select(o => o.Timezone).SingleAsync(ct);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timezone);
        return TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime;
    }

    public async Task<DateOnly> TodayAsync(CancellationToken ct) => DateOnly.FromDateTime(await LocalNowAsync(ct));
}

public static partial class BangladeshPhone
{
    /// <summary>Accepts 01XXXXXXXXX, 8801XXXXXXXXX or +8801XXXXXXXXX (operators 013–019); returns +8801XXXXXXXXX.</summary>
    public static string? Normalize(string? input)
    {
        if (input is null)
        {
            return null;
        }

        var digits = input.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        var match = PhonePattern().Match(digits);
        return match.Success ? "+880" + match.Groups["local"].Value : null;
    }

    [GeneratedRegex(@"^(?:\+?88)?0(?<local>1[3-9]\d{8})$")]
    private static partial Regex PhonePattern();
}

public static class BookingCodes
{
    // Crockford base32 without easily confused characters (no I, L, O, U).
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string New() =>
        string.Create(6, 0, (span, _) =>
        {
            Span<byte> bytes = stackalloc byte[6];
            RandomNumberGenerator.Fill(bytes);
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = Alphabet[bytes[i] % Alphabet.Length];
            }
        });
}

internal static class HealthcareText
{
    public static string Snake<TEnum>(TEnum value) where TEnum : struct, Enum =>
        string.Concat(value.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

    public static TEnum? Parse<TEnum>(string? value) where TEnum : struct, Enum =>
        value is not null && Enum.TryParse<TEnum>(value.Replace("_", "", StringComparison.Ordinal), true, out var parsed)
            && Snake(parsed) == value
            ? parsed
            : null;
}
