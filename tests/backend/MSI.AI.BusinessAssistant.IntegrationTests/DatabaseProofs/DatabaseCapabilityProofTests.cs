using Microsoft.EntityFrameworkCore;
using Npgsql;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace MSI.AI.BusinessAssistant.IntegrationTests.DatabaseProofs;

/// <summary>
/// Phase 1 proofs listed in docs/DATABASE.md §11. Each test answers one "does this
/// design decision really work on our pinned stack?" question.
/// </summary>
public sealed class DatabaseCapabilityProofTests(PostgresFixture postgres)
{
    private static readonly Guid OrgA = Guid.CreateVersion7();
    private static readonly Guid OrgB = Guid.CreateVersion7();

    private async Task<string> CreateSchemaAsync(CancellationToken ct)
    {
        var connectionString = await postgres.CreateDatabaseAsync(ct);
        await using var db = ProofDbContext.Create(connectionString, OrgA);
        await db.Database.EnsureCreatedAsync(ct);
        db.Organizations.AddRange(new ProofOrganization { Id = OrgA }, new ProofOrganization { Id = OrgB });
        await db.SaveChangesAsync(ct);
        return connectionString;
    }

    [Fact]
    public async Task Composite_tenant_foreign_key_rejects_cross_tenant_reference()
    {
        var ct = TestContext.Current.CancellationToken;
        var cs = await CreateSchemaAsync(ct);
        var parentOfA = new ProofParent { OrganizationId = OrgA, Name = "A" };

        await using (var db = ProofDbContext.Create(cs, OrgA))
        {
            db.Parents.Add(parentOfA);
            db.Children.Add(new ProofChild { OrganizationId = OrgA, ParentId = parentOfA.Id });
            await db.SaveChangesAsync(ct);
        }

        // A row of tenant B pointing at tenant A's parent: the database must refuse it.
        await using (var db = ProofDbContext.Create(cs, OrgB))
        {
            db.Children.Add(new ProofChild { OrganizationId = OrgB, ParentId = parentOfA.Id });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
            var pg = Assert.IsType<PostgresException>(error.InnerException);
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, pg.SqlState);
        }
    }

    [Fact]
    public async Task Optional_composite_foreign_key_accepts_null_and_rejects_cross_tenant_value()
    {
        var ct = TestContext.Current.CancellationToken;
        var cs = await CreateSchemaAsync(ct);
        var parentOfA = new ProofParent { OrganizationId = OrgA, Name = "A" };
        var parentOfB = new ProofParent { OrganizationId = OrgB, Name = "B" };

        await using (var db = ProofDbContext.Create(cs, OrgA))
        {
            db.Parents.AddRange(parentOfA, parentOfB);
            await db.SaveChangesAsync(ct);
        }

        await using (var db = ProofDbContext.Create(cs, OrgB))
        {
            var child = new ProofChild { OrganizationId = OrgB, ParentId = parentOfB.Id, OptionalParentId = null };
            db.Children.Add(child);
            await db.SaveChangesAsync(ct);   // NULL optional reference is allowed

            child.OptionalParentId = parentOfA.Id;   // cross-tenant optional reference
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
        }
    }

    [Fact]
    public async Task Named_tenant_query_filter_hides_other_tenants_and_can_be_ignored_explicitly()
    {
        var ct = TestContext.Current.CancellationToken;
        var cs = await CreateSchemaAsync(ct);

        await using (var db = ProofDbContext.Create(cs, OrgA))
        {
            db.Parents.AddRange(
                new ProofParent { OrganizationId = OrgA, Name = "a1" },
                new ProofParent { OrganizationId = OrgB, Name = "b1" });
            await db.SaveChangesAsync(ct);
        }

        await using (var db = ProofDbContext.Create(cs, OrgA))
        {
            var visible = await db.Parents.Select(p => p.Name).ToListAsync(ct);
            Assert.Equal(["a1"], visible);

            var all = await db.Parents.IgnoreQueryFilters([ProofDbContext.TenantFilter]).CountAsync(ct);
            Assert.Equal(2, all);
        }
    }

    [Fact]
    public async Task Xmin_row_version_detects_concurrent_update()
    {
        var ct = TestContext.Current.CancellationToken;
        var cs = await CreateSchemaAsync(ct);
        var parent = new ProofParent { OrganizationId = OrgA, Name = "original" };
        await using (var db = ProofDbContext.Create(cs, OrgA))
        {
            db.Parents.Add(parent);
            await db.SaveChangesAsync(ct);
        }

        await using var first = ProofDbContext.Create(cs, OrgA);
        await using var second = ProofDbContext.Create(cs, OrgA);
        var a = await first.Parents.SingleAsync(p => p.Id == parent.Id, ct);
        var b = await second.Parents.SingleAsync(p => p.Id == parent.Id, ct);

        a.Name = "first writer";
        await first.SaveChangesAsync(ct);

        b.Name = "second writer";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(ct));
    }

    [Fact]
    public async Task Pgvector_cosine_search_with_hnsw_and_iterative_scan_returns_only_own_tenant()
    {
        var ct = TestContext.Current.CancellationToken;
        var cs = await CreateSchemaAsync(ct);

        await using (var db = ProofDbContext.Create(cs, OrgA))
        {
            db.Chunks.AddRange(
                new ProofChunk { OrganizationId = OrgA, Content = "scaling fee", Embedding = new Vector(new float[] { 1, 0, 0 }) },
                new ProofChunk { OrganizationId = OrgA, Content = "root canal", Embedding = new Vector(new float[] { 0, 1, 0 }) },
                new ProofChunk { OrganizationId = OrgB, Content = "other clinic", Embedding = new Vector(new float[] { 1, 0, 0.01f }) });
            await db.SaveChangesAsync(ct);
        }

        await using (var db = ProofDbContext.Create(cs, OrgA))
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlRawAsync("SET LOCAL hnsw.iterative_scan = relaxed_order", ct);
            await db.Database.ExecuteSqlRawAsync("SET LOCAL enable_seqscan = off", ct); // force the HNSW index

            var query = new Vector(new float[] { 1, 0, 0 });
            var results = await db.Chunks
                .Where(c => c.OrganizationId == OrgA)
                .OrderBy(c => c.Embedding.CosineDistance(query))
                .Take(2)
                .Select(c => c.Content)
                .ToListAsync(ct);
            await tx.CommitAsync(ct);

            Assert.Equal(["scaling fee", "root canal"], results);
        }

        // The HNSW and trigram indexes exist as designed.
        await using var connection = new NpgsqlConnection(cs);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            "SELECT indexdef FROM pg_indexes WHERE tablename = 'chunks' ORDER BY indexname", connection);
        var definitions = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                definitions.Add(reader.GetString(0));
            }
        }

        Assert.Contains(definitions, d => d.Contains("USING hnsw", StringComparison.Ordinal)
                                          && d.Contains("vector_cosine_ops", StringComparison.Ordinal));
        Assert.Contains(definitions, d => d.Contains("gin_trgm_ops", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Concurrent_serial_booking_never_overbooks_and_never_repeats_a_serial()
    {
        var ct = TestContext.Current.CancellationToken;
        var cs = await CreateSchemaAsync(ct);
        var session = new ProofSession { OrganizationId = OrgA, Capacity = 5 };
        await using (var db = ProofDbContext.Create(cs, OrgA))
        {
            db.Sessions.Add(session);
            await db.SaveChangesAsync(ct);
        }

        // 20 patients try to book the last 5 serials at the same moment.
        var attempts = Enumerable.Range(0, 20).Select(async _ =>
        {
            await using var db = ProofDbContext.Create(cs, OrgA);
            var serials = await db.Database.SqlQuery<int>($"""
                UPDATE sessions
                SET booked_count = booked_count + 1, last_serial_no = last_serial_no + 1
                WHERE id = {session.Id} AND organization_id = {OrgA} AND booked_count < capacity
                RETURNING last_serial_no AS "Value"
                """).ToListAsync(ct);
            return serials.Count == 1 ? serials[0] : (int?)null;
        });

        var results = await Task.WhenAll(attempts);
        var granted = results.Where(r => r.HasValue).Select(r => r!.Value).Order().ToList();

        Assert.Equal([1, 2, 3, 4, 5], granted);
        Assert.Equal(15, results.Count(r => r is null));

        // The CHECK constraint is the last line of defence.
        await using var verify = ProofDbContext.Create(cs, OrgA);
        var error = await Assert.ThrowsAsync<PostgresException>(() => verify.Database.ExecuteSqlAsync(
            $"UPDATE sessions SET booked_count = capacity + 1 WHERE id = {session.Id}", ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }
}
