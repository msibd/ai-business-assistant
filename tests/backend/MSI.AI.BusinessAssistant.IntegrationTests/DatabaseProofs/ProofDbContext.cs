using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace MSI.AI.BusinessAssistant.IntegrationTests.DatabaseProofs;

// Test-only model. It proves that the database techniques chosen in docs/DATABASE.md
// work with EF Core 10 + Npgsql 10 + Pgvector.EntityFrameworkCore 0.3.0 + PostgreSQL 18,
// before any production entity depends on them. No production migration is involved.

internal sealed class ProofOrganization
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
}

internal sealed class ProofParent
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; init; }
    public string Name { get; set; } = string.Empty;
    public uint Version { get; private set; }
}

internal sealed class ProofChild
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; init; }
    public Guid ParentId { get; init; }
    public Guid? OptionalParentId { get; set; }
}

internal sealed class ProofChunk
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; init; }
    public string Content { get; init; } = string.Empty;
    public Vector Embedding { get; init; } = null!;
}

internal sealed class ProofSession
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; init; }
    public int Capacity { get; init; }
    public int BookedCount { get; init; }
    public int LastSerialNo { get; init; }
}

internal sealed class ProofDbContext(DbContextOptions<ProofDbContext> options, Guid currentOrganizationId)
    : DbContext(options)
{
    public const string TenantFilter = "Tenant";

    public Guid CurrentOrganizationId { get; } = currentOrganizationId;

    public DbSet<ProofOrganization> Organizations => Set<ProofOrganization>();
    public DbSet<ProofParent> Parents => Set<ProofParent>();
    public DbSet<ProofChild> Children => Set<ProofChild>();
    public DbSet<ProofChunk> Chunks => Set<ProofChunk>();
    public DbSet<ProofSession> Sessions => Set<ProofSession>();

    public static ProofDbContext Create(string connectionString, Guid currentOrganizationId)
    {
        var options = new DbContextOptionsBuilder<ProofDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.UseVector())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new ProofDbContext(options, currentOrganizationId);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasPostgresExtension("vector");
        b.HasPostgresExtension("pg_trgm");

        b.Entity<ProofOrganization>().ToTable("organizations");

        b.Entity<ProofParent>(e =>
        {
            e.ToTable("parents");
            e.HasKey(x => x.Id);
            e.HasAlternateKey(x => new { x.OrganizationId, x.Id });
            e.HasOne<ProofOrganization>().WithMany().HasForeignKey(x => x.OrganizationId);
            e.Property(x => x.Version).IsRowVersion();
            e.HasQueryFilter(TenantFilter, x => x.OrganizationId == CurrentOrganizationId);
        });

        b.Entity<ProofChild>(e =>
        {
            e.ToTable("children");
            e.HasKey(x => x.Id);
            e.HasOne<ProofOrganization>().WithMany().HasForeignKey(x => x.OrganizationId);
            e.HasOne<ProofParent>().WithMany()
                .HasForeignKey(x => new { x.OrganizationId, x.ParentId })
                .HasPrincipalKey(p => new { p.OrganizationId, p.Id })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProofParent>().WithMany()
                .HasForeignKey(x => new { x.OrganizationId, x.OptionalParentId })
                .HasPrincipalKey(p => new { p.OrganizationId, p.Id })
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(TenantFilter, x => x.OrganizationId == CurrentOrganizationId);
        });

        b.Entity<ProofChunk>(e =>
        {
            e.ToTable("chunks");
            e.HasKey(x => x.Id);
            e.Property(x => x.Embedding).HasColumnType("vector(3)");
            e.HasIndex(x => x.Embedding)
                .HasMethod("hnsw")
                .HasOperators("vector_cosine_ops")
                .HasStorageParameter("m", 16)
                .HasStorageParameter("ef_construction", 64);
            e.HasIndex(x => x.Content).HasMethod("gin").HasOperators("gin_trgm_ops");
            e.HasIndex(x => x.OrganizationId);
        });

        b.Entity<ProofSession>(e =>
        {
            e.ToTable("sessions", t =>
                t.HasCheckConstraint("ck_sessions_booked", "booked_count >= 0 AND booked_count <= capacity"));
            e.HasKey(x => x.Id);
        });
    }
}
