using Microsoft.EntityFrameworkCore;

namespace TransactionProcessing.ConfigurationService.Hosting;

public sealed class ConfigurationServiceDbContext(DbContextOptions<ConfigurationServiceDbContext> options) : DbContext(options)
{
    public DbSet<ServiceRegistration> Services => Set<ServiceRegistration>();
    public DbSet<ConfigurationLayer> Layers => Set<ConfigurationLayer>();
    public DbSet<LayerAssignment> LayerAssignments => Set<LayerAssignment>();
    public DbSet<PublishedConfiguration> PublishedConfigurations => Set<PublishedConfiguration>();
    public DbSet<ConfigurationRevision> Revisions => Set<ConfigurationRevision>();
    public DbSet<RuntimeApiKey> ApiKeys => Set<RuntimeApiKey>();
    public DbSet<OperatorAccount> OperatorAccounts => Set<OperatorAccount>();
    public DbSet<ConfigurationAuditEntry> AuditEntries => Set<ConfigurationAuditEntry>();
    public DbSet<SeedImport> SeedImports => Set<SeedImport>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ServiceRegistration>().HasKey(service => service.ServiceId);
        modelBuilder.Entity<ServiceRegistration>().Property(service => service.ServiceId).HasMaxLength(120);
        modelBuilder.Entity<ServiceRegistration>().Property(service => service.DisplayName).HasMaxLength(200);

        modelBuilder.Entity<ConfigurationLayer>().HasKey(layer => layer.Id);
        modelBuilder.Entity<ConfigurationLayer>().Property(layer => layer.Name).HasMaxLength(160);
        modelBuilder.Entity<ConfigurationLayer>().Property(layer => layer.Scope).HasConversion<string>().HasMaxLength(24);
        modelBuilder.Entity<ConfigurationLayer>().Property(layer => layer.ServiceId).HasMaxLength(120);
        modelBuilder.Entity<ConfigurationLayer>().Property(layer => layer.EnvironmentName).HasMaxLength(80);
        modelBuilder.Entity<ConfigurationLayer>().HasIndex(layer => new { layer.Scope, layer.ServiceId, layer.EnvironmentName, layer.Name }).IsUnique();

        modelBuilder.Entity<LayerAssignment>().HasKey(assignment => new { assignment.ServiceId, assignment.EnvironmentName, assignment.LayerId });
        modelBuilder.Entity<LayerAssignment>().Property(assignment => assignment.ServiceId).HasMaxLength(120);
        modelBuilder.Entity<LayerAssignment>().Property(assignment => assignment.EnvironmentName).HasMaxLength(80);
        modelBuilder.Entity<LayerAssignment>().HasOne(assignment => assignment.Layer).WithMany().HasForeignKey(assignment => assignment.LayerId);

        modelBuilder.Entity<PublishedConfiguration>().HasKey(configuration => new { configuration.ServiceId, configuration.EnvironmentName });
        modelBuilder.Entity<PublishedConfiguration>().Property(configuration => configuration.ServiceId).HasMaxLength(120);
        modelBuilder.Entity<PublishedConfiguration>().Property(configuration => configuration.EnvironmentName).HasMaxLength(80);
        modelBuilder.Entity<PublishedConfiguration>().Property(configuration => configuration.ETag).HasMaxLength(80);

        modelBuilder.Entity<ConfigurationRevision>().HasKey(revision => revision.Id);
        modelBuilder.Entity<ConfigurationRevision>().Property(revision => revision.ServiceId).HasMaxLength(120);
        modelBuilder.Entity<ConfigurationRevision>().Property(revision => revision.EnvironmentName).HasMaxLength(80);
        modelBuilder.Entity<ConfigurationRevision>().Property(revision => revision.Actor).HasMaxLength(120);
        modelBuilder.Entity<ConfigurationRevision>().Property(revision => revision.ChangeNote).HasMaxLength(500);
        modelBuilder.Entity<ConfigurationRevision>().HasIndex(revision => new { revision.ServiceId, revision.EnvironmentName, revision.Revision }).IsUnique();

        modelBuilder.Entity<RuntimeApiKey>().HasKey(key => key.Id);
        modelBuilder.Entity<RuntimeApiKey>().Property(key => key.ServiceId).HasMaxLength(120);
        modelBuilder.Entity<RuntimeApiKey>().Property(key => key.EnvironmentName).HasMaxLength(80);
        modelBuilder.Entity<RuntimeApiKey>().Property(key => key.Name).HasMaxLength(120);
        modelBuilder.Entity<RuntimeApiKey>().Property(key => key.Hash).HasMaxLength(64);
        modelBuilder.Entity<RuntimeApiKey>().HasIndex(key => key.Hash).IsUnique();

        modelBuilder.Entity<OperatorAccount>().HasKey(account => account.Username);
        modelBuilder.Entity<OperatorAccount>().Property(account => account.Username).HasMaxLength(120);
        modelBuilder.Entity<OperatorAccount>().Property(account => account.PasswordHash).HasMaxLength(64);
        modelBuilder.Entity<OperatorAccount>().Property(account => account.PasswordSalt).HasMaxLength(64);

        modelBuilder.Entity<ConfigurationAuditEntry>().HasKey(entry => entry.Id);
        modelBuilder.Entity<ConfigurationAuditEntry>().Property(entry => entry.Actor).HasMaxLength(120);
        modelBuilder.Entity<ConfigurationAuditEntry>().Property(entry => entry.Action).HasMaxLength(80);
        modelBuilder.Entity<ConfigurationAuditEntry>().Property(entry => entry.Target).HasMaxLength(240);
        modelBuilder.Entity<ConfigurationAuditEntry>().Property(entry => entry.ChangeNote).HasMaxLength(500);

        modelBuilder.Entity<SeedImport>().HasKey(seed => seed.SeedId);
        modelBuilder.Entity<SeedImport>().Property(seed => seed.SeedId).HasMaxLength(120);
        modelBuilder.Entity<SeedImport>().Property(seed => seed.Actor).HasMaxLength(120);
    }
}

public sealed class ServiceRegistration
{
    public required string ServiceId { get; set; }
    public required string DisplayName { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum LayerScope
{
    Shared,
    Instance,
    Service
}

public sealed class ConfigurationLayer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Layer precedence. Shared-layer order is global; instance and service-layer order is scoped by layer identity.</summary>
    public int SortOrder { get; set; }
    public required string Name { get; set; }
    public LayerScope Scope { get; set; }
    public string? ServiceId { get; set; }
    public string? EnvironmentName { get; set; }
    public required string JsonDocument { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class LayerAssignment
{
    public required string ServiceId { get; set; }
    public required string EnvironmentName { get; set; }
    public Guid LayerId { get; set; }
    public bool Enabled { get; set; } = true;
    public ConfigurationLayer? Layer { get; set; }
}

public sealed class PublishedConfiguration
{
    public required string ServiceId { get; set; }
    public required string EnvironmentName { get; set; }
    public int Revision { get; set; }
    public required string ETag { get; set; }
    public required string JsonDocument { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
}

public sealed class ConfigurationRevision
{
    public long Id { get; set; }
    public required string ServiceId { get; set; }
    public required string EnvironmentName { get; set; }
    public int Revision { get; set; }
    public required string JsonDocument { get; set; }
    public required string Actor { get; set; }
    public string? ChangeNote { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
}

public sealed class RuntimeApiKey
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string ServiceId { get; set; }
    public required string EnvironmentName { get; set; }
    public required string Name { get; set; }
    public required string Hash { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RevokedAt { get; set; }
}

public sealed class OperatorAccount
{
    public required string Username { get; set; }
    public required string PasswordSalt { get; set; }
    public required string PasswordHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ConfigurationAuditEntry
{
    public long Id { get; set; }
    public required string Actor { get; set; }
    public required string Action { get; set; }
    public required string Target { get; set; }
    public string? ChangeNote { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SeedImport
{
    public required string SeedId { get; set; }
    public required string Actor { get; set; }
    public DateTimeOffset ImportedAt { get; set; } = DateTimeOffset.UtcNow;
}
