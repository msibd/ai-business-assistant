using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence;

/// <summary>
/// Serial reservation as single atomic UPDATE statements (DATABASE.md §5.7). The row lock taken by UPDATE
/// serializes concurrent bookings on the same session only; the WHERE clause makes overbooking impossible and
/// the CHECK constraint is the last line of defence. Runs on the request's DbContext, so it joins the caller's
/// transaction. Parameters are bound (interpolated SQL is parameterized by EF Core), never concatenated.
/// </summary>
internal sealed class SerialAllocator(AppDbContext db, ITenantContext tenant) : ISerialAllocator
{
    public async Task<int?> TryReserveAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var organizationId = tenant.OrganizationId ?? throw new InvalidOperationException("Tenant is not set.");
        var serials = await db.Database.SqlQuery<int>($"""
            UPDATE appointment_sessions
            SET booked_count = booked_count + 1, last_serial_no = last_serial_no + 1
            WHERE id = {sessionId} AND organization_id = {organizationId}
              AND status = 'open' AND booked_count < capacity
            RETURNING last_serial_no AS "Value"
            """).ToListAsync(cancellationToken);
        return serials.Count == 1 ? serials[0] : null;
    }

    public async Task ReleaseAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var organizationId = tenant.OrganizationId ?? throw new InvalidOperationException("Tenant is not set.");
        await db.Database.ExecuteSqlAsync($"""
            UPDATE appointment_sessions
            SET booked_count = booked_count - 1
            WHERE id = {sessionId} AND organization_id = {organizationId} AND booked_count > 0
            """, cancellationToken);
    }
}
