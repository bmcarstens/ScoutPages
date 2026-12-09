using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ScoutPages.Core.Entities;

namespace ScoutPages.Infrastructure.Data;

/// <summary>Names of the query filters, so code can skip one (soft delete) without skipping another (the unit).</summary>
public static class QueryFilters
{
    /// <summary>Hides soft-deleted rows. Skip with IgnoreQueryFilters([QueryFilters.SoftDelete]).</summary>
    public const string SoftDelete = "SoftDelete";
    /// <summary>Guardian/emergency contact links count only once confirmed.</summary>
    public const string Confirmed = "Confirmed";
    /// <summary>
    /// Only the current unit's rows. Never skipped, except where code deliberately works across units (the
    /// System Admin unit's screen, startup) and then always with an explicit OrganizationId condition.
    /// </summary>
    public const string Tenant = "Tenant";
    /// <summary>Everything except the unit filter: use instead of a bare IgnoreQueryFilters().</summary>
    public static readonly string[] AllButTenant = [SoftDelete, Confirmed];
}

public class AppDbContext(DbContextOptions<AppDbContext> options, ScoutPages.Core.Interfaces.ITenantProvider? tenant = null)
    : IdentityUserContext<User, int>(options)
{
    public const int EquipmentTypeMaxLength = 100;
    /// <summary>The current unit, or -1 (matches nothing) when none is chosen.</summary>
    public int TenantId => tenant?.OrganizationId ?? -1;

    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<UserPosition> UserPositions => Set<UserPosition>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRoleAssignment> UserRoleAssignments => Set<UserRoleAssignment>();
    public DbSet<UserRelationship> UserRelationships => Set<UserRelationship>();
    public DbSet<Rank> Ranks => Set<Rank>();
    public DbSet<HealthFormType> HealthFormTypes => Set<HealthFormType>();
    public DbSet<Award> Awards => Set<Award>();
    public DbSet<Icon> Icons => Set<Icon>();
    public DbSet<UserAward> UserAwards => Set<UserAward>();
    public DbSet<SwimClassification> SwimClassifications => Set<SwimClassification>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<SiteSetting> SiteSettings => Set<SiteSetting>();
    public DbSet<Invitation> Invitations => Set<Invitation>();

    public DbSet<Event> Events => Set<Event>();
    public DbSet<RevokedToken> RevokedTokens => Set<RevokedToken>();
    public DbSet<EventUnit> EventUnits => Set<EventUnit>();
    public DbSet<EventCost> EventCosts => Set<EventCost>();
    public DbSet<EventQuestion> EventQuestions => Set<EventQuestion>();
    public DbSet<EventQuestionOption> EventQuestionOptions => Set<EventQuestionOption>();
    public DbSet<EventRsvp> EventRsvps => Set<EventRsvp>();
    public DbSet<EventQuestionResponse> EventQuestionResponses => Set<EventQuestionResponse>();
    public DbSet<EventRsvpDocument> EventRsvpDocuments => Set<EventRsvpDocument>();
    public DbSet<EventAssignment> EventAssignments => Set<EventAssignment>();
    public DbSet<EventAttendance> EventAttendances => Set<EventAttendance>();
    public DbSet<EventKioskLink> EventKioskLinks => Set<EventKioskLink>();
    public DbSet<EventPositionType> EventPositionTypes => Set<EventPositionType>();
    public DbSet<ItemList> ItemLists => Set<ItemList>();
    public DbSet<ItemListItem> ItemListItems => Set<ItemListItem>();
    public DbSet<EventDocument> EventDocuments => Set<EventDocument>();
    public DbSet<EventMessage> EventMessages => Set<EventMessage>();
    public DbSet<EventMessagePhoto> EventMessagePhotos => Set<EventMessagePhoto>();
    public DbSet<EventEquipment> EventEquipment => Set<EventEquipment>();
    public DbSet<EventEditor> EventEditors => Set<EventEditor>();

    public DbSet<Post> Posts => Set<Post>();
    public DbSet<PostDocument> PostDocuments => Set<PostDocument>();
    public DbSet<PostRsvp> PostRsvps => Set<PostRsvp>();
    public DbSet<PostQuestion> PostQuestions => Set<PostQuestion>();
    public DbSet<PostQuestionOption> PostQuestionOptions => Set<PostQuestionOption>();
    public DbSet<PostResponse> PostResponses => Set<PostResponse>();
    public DbSet<PostAnswer> PostAnswers => Set<PostAnswer>();
    public DbSet<PostEditor> PostEditors => Set<PostEditor>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentSharedWith> DocumentSharedWith => Set<DocumentSharedWith>();
    public DbSet<Equipment> Equipment => Set<Equipment>();
    public DbSet<EquipmentCheckout> EquipmentCheckouts => Set<EquipmentCheckout>();
    public DbSet<Channel> Channels => Set<Channel>();
    public DbSet<ChannelMember> ChannelMembers => Set<ChannelMember>();
    public DbSet<ChannelMessage> ChannelMessages => Set<ChannelMessage>();
    public DbSet<SentEmail> SentEmails => Set<SentEmail>();
    public DbSet<ChannelMessagePhoto> ChannelMessagePhotos => Set<ChannelMessagePhoto>();
    public DbSet<ChannelMessageDocument> ChannelMessageDocuments => Set<ChannelMessageDocument>();
    public DbSet<ChannelGroup> ChannelGroups => Set<ChannelGroup>();
    public DbSet<ChannelMessageEdit> ChannelMessageEdits => Set<ChannelMessageEdit>();

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        // DateOnly stored as a date-time column for portability across all providers.
        b.Properties<DateOnly>().HaveConversion<DateOnlyConverter>();
        // All timestamps are UTC. Providers like SQLite/MySQL return Kind=Unspecified, which would be
        // serialized without "Z" and shown in the wrong time zone; PostgreSQL rejects non-UTC values.
        b.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        b.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
        b.Properties<decimal>().HavePrecision(18, 2);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        foreach (var et in b.Model.GetEntityTypes().ToList())
        {
            var type = et.ClrType;
            // Every row belongs to one unit: only the current unit's rows are ever visible (named "Tenant").
            if (typeof(IOrgScoped).IsAssignableFrom(type))
            {
                var p = Expression.Parameter(type, "e");
                var tenantId = Expression.Property(Expression.Constant(this), nameof(TenantId));
                var body = Expression.Equal(Expression.Property(p, nameof(IOrgScoped.OrganizationId)), tenantId);
                b.Entity(type).HasQueryFilter(QueryFilters.Tenant, Expression.Lambda(body, p));
                b.Entity(type).HasOne(typeof(Organization)).WithMany().HasForeignKey(nameof(IOrgScoped.OrganizationId));
            }
            // Hide soft-deleted rows everywhere except Users (users stay joinable so history keeps its authors).
            if (typeof(BaseEntity).IsAssignableFrom(type))
            {
                var p = Expression.Parameter(type, "e");
                var body = Expression.Not(Expression.Property(p, nameof(ISoftDelete.IsDeleted)));
                b.Entity(type).HasQueryFilter(QueryFilters.SoftDelete, Expression.Lambda(body, p));
            }
        }

        // Relationships also need confirmation by the related person before they count anywhere.
        // Pending ones are read with IgnoreQueryFilters(QueryFilters.AllButTenant) plus an explicit !IsDeleted.
        b.Entity<UserRelationship>().HasQueryFilter(QueryFilters.Confirmed, r => r.ConfirmedAt != null);

        b.Entity<Organization>(e =>
        {
            e.Property(o => o.Slug).HasMaxLength(40);
            e.Property(o => o.Name).HasMaxLength(200);
            e.HasIndex(o => o.Slug).IsUnique();
            e.Property(o => o.CustomDomain).HasMaxLength(253);
            e.HasIndex(o => o.CustomDomain).IsUnique();
            e.Property(o => o.City).HasMaxLength(100);
            e.Property(o => o.State).HasMaxLength(50);
        });

        // Identity composite keys: keep them short so MySQL's 3072-byte index limit is never hit.
        b.Entity<Microsoft.AspNetCore.Identity.IdentityUserLogin<int>>(e =>
        {
            e.Property(l => l.LoginProvider).HasMaxLength(128);
            e.Property(l => l.ProviderKey).HasMaxLength(128);
        });
        b.Entity<Microsoft.AspNetCore.Identity.IdentityUserToken<int>>(e =>
        {
            e.Property(t => t.LoginProvider).HasMaxLength(128);
            e.Property(t => t.Name).HasMaxLength(128);
        });

        // Was a count of drivers; now yes/no, kept in the same column (any count above 0 is yes).
        b.Entity<Event>().Property(x => x.DriversNeeded).HasConversion(v => v ? 1 : 0, v => v > 0);

        b.Entity<RevokedToken>(e =>
        {
            e.Property(t => t.Jti).HasMaxLength(64);
            e.HasIndex(t => t.Jti).IsUnique();
            e.HasIndex(t => t.ExpiresAt);
        });

        b.Entity<User>(e =>
        {
            // Accounts are per unit: the user name (the email) is unique within a unit, not across the site.
            e.HasIndex(u => u.NormalizedUserName).HasDatabaseName("UserNameIndex").IsUnique(false);
            e.HasIndex(u => new { u.OrganizationId, u.NormalizedUserName }).IsUnique();
            e.Property(u => u.DisplayName).HasMaxLength(200);
            e.Property(u => u.Allergies).HasMaxLength(1000);
            e.Property(u => u.ScoutAccountId).HasMaxLength(50);
            e.Property(u => u.CalendarToken).HasMaxLength(64);
            e.Property(u => u.MfaMethod).HasMaxLength(20);
            e.HasIndex(u => u.CalendarToken).IsUnique();
            e.HasOne(u => u.HealthDocument).WithMany().HasForeignKey(u => u.HealthDocumentId);
            e.HasOne(u => u.InsuranceDocument).WithMany().HasForeignKey(u => u.InsuranceDocumentId);
            e.HasOne(u => u.PhotoDocument).WithMany().HasForeignKey(u => u.PhotoDocumentId);
            e.HasOne<User>().WithMany().HasForeignKey(u => u.PrimaryContactUserId);
        });
        b.Entity<UserRelationship>(e =>
        {
            e.HasOne(r => r.User).WithMany(u => u.Relationships).HasForeignKey(r => r.UserId);
            e.HasOne(r => r.RelatedUser).WithMany(u => u.RelatedTo).HasForeignKey(r => r.RelatedUserId);
            e.HasIndex(r => new { r.UserId, r.RelatedUserId, r.Type });
        });
        b.Entity<Document>(e =>
        {
            e.HasOne(d => d.User).WithMany().HasForeignKey(d => d.UserId);
            e.HasOne<HealthFormType>().WithMany().HasForeignKey(d => d.HealthFormTypeId);
            e.Property(d => d.StoragePath).HasMaxLength(500);
            e.Property(d => d.FileName).HasMaxLength(255);
            e.Property(d => d.ContentType).HasMaxLength(255);
            e.Property(d => d.Extension).HasMaxLength(16);
        });
        b.Entity<EventRsvp>(e =>
        {
            e.HasOne(r => r.User).WithMany().HasForeignKey(r => r.UserId);
            e.HasOne(r => r.EmergencyContact).WithMany().HasForeignKey(r => r.EmergencyContactUserId);
            e.HasIndex(r => new { r.EventId, r.UserId, r.IsCurrent });
        });
        b.Entity<Post>().HasOne(p => p.Author).WithMany().HasForeignKey(p => p.AuthorUserId);
        b.Entity<Post>().Property(p => p.PageSlug).HasMaxLength(80);
        b.Entity<Post>().HasIndex(p => new { p.OrganizationId, p.PageSlug });
        b.Entity<EventAssignment>().HasIndex(a => new { a.EventId, a.PositionTypeId });
        b.Entity<EventAttendance>().HasIndex(a => new { a.EventId, a.UserId });
        b.Entity<EventKioskLink>(e =>
        {
            e.HasOne(k => k.CreatedBy).WithMany().HasForeignKey(k => k.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.Property(k => k.TokenHash).HasMaxLength(64);
            e.Property(k => k.TokenProtected).HasMaxLength(500);
            e.HasIndex(k => k.TokenHash);
        });
        b.Entity<EventPositionType>().Property(p => p.Title).HasMaxLength(100);
        b.Entity<ItemList>(e =>
        {
            e.Property(l => l.Name).HasMaxLength(200);
            e.Property(l => l.Description).HasMaxLength(1000);
        });
        b.Entity<ItemListItem>(e =>
        {
            e.HasOne(i => i.List).WithMany(l => l.Items).HasForeignKey(i => i.ListId);
            e.Property(i => i.Name).HasMaxLength(200);
            e.Property(i => i.Description).HasMaxLength(1000);
            e.HasIndex(i => new { i.ListId, i.SortOrder });
        });
        b.Entity<EventQuestion>().HasOne<ItemList>().WithMany().HasForeignKey(q => q.ListId);
        b.Entity<PostQuestion>().HasOne<ItemList>().WithMany().HasForeignKey(q => q.ListId);
        b.Entity<PostQuestionOption>().HasOne<ItemListItem>().WithMany().HasForeignKey(o => o.ListItemId);
        b.Entity<PostResponse>().HasIndex(r => new { r.PostId, r.UserId, r.IsCurrent });
        b.Entity<PostAnswer>(e =>
        {
            e.HasOne<PostQuestion>().WithMany().HasForeignKey(a => a.QuestionId);
            e.HasOne<PostQuestionOption>().WithMany().HasForeignKey(a => a.OptionId);
        });
        b.Entity<EventQuestionOption>().HasOne<ItemListItem>().WithMany().HasForeignKey(o => o.ListItemId);
        b.Entity<EquipmentCheckout>().Property(c => c.CheckinNotes).HasMaxLength(1000);
        b.Entity<Equipment>().Property(e => e.Type).HasMaxLength(EquipmentTypeMaxLength);
        b.Entity<ChannelMember>().HasIndex(m => new { m.ChannelId, m.UserId });
        b.Entity<ChannelMessage>().HasIndex(m => new { m.ChannelId, m.SentAt });
        b.Entity<ChannelMessage>().HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId);
        b.Entity<ChannelMessage>().HasOne(m => m.RemovedBy).WithMany().HasForeignKey(m => m.RemovedByUserId);
        b.Entity<ChannelGroup>().HasIndex(g => g.ChannelId);
        b.Entity<ChannelMessageEdit>().HasIndex(e => e.ChannelMessageId);
        b.Entity<PostEditor>().HasIndex(e => new { e.PostId, e.UserId });
        b.Entity<EventEditor>().HasIndex(e => new { e.EventId, e.UserId });
        b.Entity<SentEmail>(e =>
        {
            e.HasOne(m => m.Sender).WithMany().HasForeignKey(m => m.SenderUserId);
            e.HasIndex(m => new { m.SenderUserId, m.SentAt });
            e.HasIndex(m => m.SentAt);
            e.Property(m => m.Audience).HasMaxLength(300);
            e.Property(m => m.Subject).HasMaxLength(200);
        });
        b.Entity<EventMessage>().HasIndex(m => new { m.EventId, m.PostedAt });
        b.Entity<Invitation>(e =>
        {
            e.HasOne(i => i.InvitedBy).WithMany().HasForeignKey(i => i.InvitedByUserId);
            e.Property(i => i.Email).HasMaxLength(256);
            e.Property(i => i.DisplayName).HasMaxLength(200);
            e.Property(i => i.TokenHash).HasMaxLength(64);
            e.Property(i => i.TokenProtected).HasMaxLength(500);
            e.HasIndex(i => i.TokenHash);
        });
        b.Entity<Icon>(e =>
        {
            e.Property(i => i.Kind).HasMaxLength(20);
            e.Property(i => i.ContentType).HasMaxLength(50);
            e.Property(i => i.StoragePath).HasMaxLength(300);
            e.HasIndex(i => new { i.Kind, i.ItemId }).IsUnique();
        });
        b.Entity<Unit>(e => { e.Property(x => x.IconVersion).HasMaxLength(20); });
        b.Entity<Rank>(e => { e.Property(x => x.IconVersion).HasMaxLength(20); });
        b.Entity<HealthFormType>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(150);
            e.Property(x => x.ShortTitle).HasMaxLength(30);
            e.Property(x => x.Url).HasMaxLength(500);
            e.Ignore(x => x.Label);
        });
        b.Entity<Position>(e => { e.Property(x => x.IconVersion).HasMaxLength(20); });
        b.Entity<Award>(e =>
        {
            e.Property(x => x.IconVersion).HasMaxLength(20);
            e.Property(a => a.Title).HasMaxLength(200);
            e.Property(a => a.Description).HasMaxLength(1000);
        });
        b.Entity<UserAward>(e =>
        {
            e.HasOne(a => a.User).WithMany(u => u.Awards).HasForeignKey(a => a.UserId);
            e.Property(a => a.Notes).HasMaxLength(500);
            e.HasIndex(a => a.UserId);
        });
        b.Entity<SiteSetting>(e =>
        {
            e.HasKey(s => new { s.OrganizationId, s.Key });
            e.Property(s => s.Key).HasMaxLength(100);
        });
        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(a => a.At);
            e.Property(a => a.Action).HasMaxLength(100);
            e.Property(a => a.EntityType).HasMaxLength(100);
            e.Property(a => a.IpAddress).HasMaxLength(64);
        });

        // Never cascade: the app never physically deletes rows, and SQL Server rejects multiple cascade paths.
        foreach (var fk in b.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyRules();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        ApplyRules();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    /// <summary>
    /// No-deletion rule: deletes of app data become soft deletes. Audit rows are append-only. New rows get the current
    /// unit; a new row with no unit (no unit chosen and none set by the code) is refused rather than saved unowned.
    /// </summary>
    private void ApplyRules()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Added && entry.Entity is IOrgScoped scoped && scoped.OrganizationId == 0)
            {
                if (tenant?.OrganizationId is not int org)
                    throw new InvalidOperationException($"A new {entry.Entity.GetType().Name} needs a unit, but none is chosen.");
                scoped.OrganizationId = org;
            }
            if (entry.Entity is AuditLog && entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Audit log entries are immutable.");

            if (entry.Entity is ISoftDelete sd && entry.State == EntityState.Deleted)
            {
                entry.State = EntityState.Modified;
                sd.IsDeleted = true;
                sd.DeletedAt = now;
            }
            if (entry.Entity is BaseEntity be && entry.State == EntityState.Modified)
                be.UpdatedAt = now;
            if (entry.Entity is User u && entry.State == EntityState.Modified)
                u.UpdatedAt = now;
        }
    }
}

public class DateOnlyConverter() : ValueConverter<DateOnly, DateTime>(
    d => d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
    d => DateOnly.FromDateTime(d));

public class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    d => d.Kind == DateTimeKind.Utc ? d : d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : DateTime.SpecifyKind(d, DateTimeKind.Utc),
    d => DateTime.SpecifyKind(d, DateTimeKind.Utc));
