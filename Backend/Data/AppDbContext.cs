using Backend.Models.Entities;

using Microsoft.EntityFrameworkCore;

namespace Backend.Data;

// DATA LAYER (EF Core):
// Represents the database session context. Configures PostgreSQL tables, relations, and LINQ queries
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<OperationalRestriction> OperationalRestrictions => Set<OperationalRestriction>();
    public DbSet<RestrictionTransitionEvent> RestrictionTransitionEvents => Set<RestrictionTransitionEvent>();
    public DbSet<CancellationAwarenessRecord> CancellationAwarenessRecords => Set<CancellationAwarenessRecord>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserRoleAssignment> UserRoleAssignments => Set<UserRoleAssignment>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationDelivery> NotificationDeliveries => Set<NotificationDelivery>();
    public DbSet<NotificationAuditEntry> NotificationAuditEntries => Set<NotificationAuditEntry>();
    public DbSet<RequiresSignature> RequiresSignatures => Set<RequiresSignature>();
    public DbSet<Signature> Signatures => Set<Signature>();
    public DbSet<RequiredSignatureOverrideEvent> RequiredSignatureOverrideEvents => Set<RequiredSignatureOverrideEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<OperationalRestriction>()
            .HasKey(r => r.RestrictionId);

        // Looks up the signature of a signing attempt by its key without scanning the table.
        modelBuilder.Entity<Signature>()
            .HasIndex(s => new { s.AttemptKey, s.SigneeId });
        modelBuilder.Entity<CancellationAwarenessRecord>(entity =>
        {
            entity.HasKey(record => record.Id);
            entity.HasIndex(record => new
            {
                record.OriginalRestrictionId,
                record.ImplementationSignerId
            })
                .HasDatabaseName("IX_CancellationAwarenessRecords_Restriction_Signer")
                .IsUnique();
            entity.Property(record => record.Outcome).HasConversion<string>();
            entity.HasOne<OperationalRestriction>()
                .WithMany()
                .HasForeignKey(record => record.OriginalRestrictionId)
                .HasConstraintName("FK_CancellationAwarenessRecords_Restriction")
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Permission>(builder =>
        {
            builder.HasKey(p => p.Id);
            builder.HasIndex(p => p.Name).IsUnique();
        });

        modelBuilder.Entity<Role>(builder =>
        {
            builder.HasKey(r => r.Id);
            builder.HasIndex(r => r.Name).IsUnique();
        });

        modelBuilder.Entity<RolePermission>(builder =>
        {
            builder.HasKey(rp => new { rp.RoleId, rp.PermissionId });
            builder.HasOne(rp => rp.Role)
                .WithMany(r => r.RolePermissions)
                .HasForeignKey(rp => rp.RoleId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.HasOne(rp => rp.Permission)
                .WithMany(p => p.RolePermissions)
                .HasForeignKey(rp => rp.PermissionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RequiresSignature>(builder =>
        {
            builder.HasKey(required => required.Id);
            builder.HasIndex(required => new
            {
                required.OperationalRestrictionId,
                required.SigneeId
            }).IsUnique();
            builder.HasOne(required => required.OperationalRestriction)
                .WithMany()
                .HasForeignKey(required => required.OperationalRestrictionId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.HasOne(required => required.Signee)
                .WithMany()
                .HasForeignKey(required => required.SigneeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Signature>().ToTable("Signature");
        modelBuilder.Entity<RequiredSignatureOverrideEvent>(builder =>
        {
            builder.HasKey(auditEvent => auditEvent.Id);
            builder.ToTable("RequiredSignatureOverrideEvents");
        });

        modelBuilder.Entity<UserRoleAssignment>(builder =>
        {
            builder.HasKey(ura => new { ura.UserId, ura.RoleId });
            builder.HasOne(ura => ura.User)
                .WithMany()
                .HasForeignKey(ura => ura.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.HasOne(ura => ura.Role)
                .WithMany(r => r.UserRoleAssignments)
                .HasForeignKey(ura => ura.RoleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.HasKey(n => n.Id);

            // Recipient must exist in Users.
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(n => n.RecipientUserId)
                .OnDelete(DeleteBehavior.Restrict);

            // A notification can belong to an OR.
            entity.HasOne(n => n.OperationalRestriction)
                .WithMany()
                .HasForeignKey(n => n.OperationalRestrictionId)
                .OnDelete(DeleteBehavior.Restrict);

            // Indexes for notification filters.
            entity.HasIndex(n => new
            {
                n.RecipientUserId,
                n.CreatedAt
            });

            entity.HasIndex(n => new
            {
                n.RecipientUserId,
                n.ReadAt
            });

            entity.HasIndex(n => new
            {
                n.RecipientUserId,
                n.RequiresAction,
                n.ResolvedAt
            });
        });

        modelBuilder.Entity<NotificationDelivery>(entity =>
        {
            entity.HasKey(d => d.Id);

            entity.HasOne(d => d.Notification)
                .WithMany(n => n.Deliveries)
                .HasForeignKey(d => d.NotificationId)
                .OnDelete(DeleteBehavior.Cascade);

            // Helps the retry worker find pending deliveries.
            entity.HasIndex(d => new
            {
                d.Status,
                d.NextAttemptAt
            });
        });

        modelBuilder.Entity<NotificationAuditEntry>(entity =>
        {
            entity.HasKey(a => a.Id);

            entity.HasOne<Notification>()
                .WithMany()
                .HasForeignKey(a => a.NotificationId)
                .OnDelete(DeleteBehavior.Restrict);

            // Lets the history of a restriction be read in time order.
            entity.HasIndex(a => new
            {
                a.OperationalRestrictionId,
                a.OccurredAt
            });
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RejectNotificationAuditChanges();
        RejectSignatureChanges();
        RejectRequiredSignatureOverrideChanges();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        RejectNotificationAuditChanges();
        RejectSignatureChanges();
        RejectRequiredSignatureOverrideChanges();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // The notification audit trail is append-only (C-021): entries can be added but never changed or deleted.
    private void RejectNotificationAuditChanges()
    {
        var hasChangedEntries = ChangeTracker.Entries<NotificationAuditEntry>()
            .Any(e => e.State is EntityState.Modified or EntityState.Deleted);

        if (hasChangedEntries)
            throw new InvalidOperationException("Notification audit entries are append-only and cannot be changed or deleted.");

        var hasChangedCancellationAwareness = ChangeTracker.Entries<CancellationAwarenessRecord>()
            .Any(e => e.State is EntityState.Modified or EntityState.Deleted);

        if (hasChangedCancellationAwareness)
            throw new InvalidOperationException("Cancellation awareness records are append-only and cannot be changed or deleted.");
    }

    private void RejectSignatureChanges()
    {
        var changed = ChangeTracker.Entries<Signature>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);

        if (changed)
            throw new InvalidOperationException("Signatures are immutable and cannot be changed or deleted.");
    }

    private void RejectRequiredSignatureOverrideChanges()
    {
        var changed = ChangeTracker.Entries<RequiredSignatureOverrideEvent>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);

        if (changed)
            throw new InvalidOperationException("Required-signature override records are append-only and cannot be changed or deleted.");
    }
}
