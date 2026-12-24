using System.Text;
using System.Text.Json;
using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArchitectPortal.Data;

public class PortalDbContext : DbContext, IPortalDb
{
    private readonly ICurrentUser _user;
    private readonly TimeProvider _time;

    public PortalDbContext(DbContextOptions<PortalDbContext> options, ICurrentUser user, TimeProvider time)
        : base(options)
    {
        _user = user;
        _time = time;
    }

    public DbSet<StaffUser> StaffUsers => Set<StaffUser>();
    public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();
    public DbSet<FeePlan> FeePlans => Set<FeePlan>();
    public DbSet<ArchRequest> Requests => Set<ArchRequest>();
    public DbSet<RequestDocument> RequestDocuments => Set<RequestDocument>();
    public DbSet<StoredFile> Files => Set<StoredFile>();
    public DbSet<Challan> Challans => Set<Challan>();
    public DbSet<PortalAccount> PortalAccounts => Set<PortalAccount>();
    public DbSet<SignUp> SignUps => Set<SignUp>();
    public DbSet<CustomerFile> CustomerFiles => Set<CustomerFile>();
    public DbSet<InspectionStage> InspectionStages => Set<InspectionStage>();
    public DbSet<InspectionStageItem> InspectionStageItems => Set<InspectionStageItem>();
    public DbSet<Inspection> Inspections => Set<Inspection>();
    public DbSet<AccessCode> AccessCodes => Set<AccessCode>();
    public DbSet<RequestMessage> Messages => Set<RequestMessage>();
    public DbSet<StatusHistory> StatusHistory => Set<StatusHistory>();
    public DbSet<Drawing> Drawings => Set<Drawing>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configuration)
    {
        configuration.Properties<string>().HaveMaxLength(200);
        configuration.Properties<decimal>().HavePrecision(18, 2);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasSequence<long>("ARCH_REQUEST_NO_SEQ");
        builder.HasSequence<long>("ARCH_CHALLAN_NO_SEQ");
        builder.HasSequence<long>("ARCH_INSPECTION_NO_SEQ");

        builder.Entity<StaffUser>(e =>
        {
            e.ToTable("ARCH_STAFF_USER");
            e.HasIndex(x => x.UserName).IsUnique();
            e.Property(x => x.PasswordHash).HasMaxLength(500);
        });
        builder.Entity<DocumentType>(e =>
        {
            e.ToTable("ARCH_DOCUMENT_TYPE");
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Description).HasMaxLength(500);
        });
        builder.Entity<FeePlan>(e =>
        {
            e.ToTable("ARCH_FEE_PLAN");
            e.HasKey(x => x.PlanId);
            e.Property(x => x.ProjectId).HasMaxLength(50);
            e.Property(x => x.PlotSize).HasMaxLength(50);
            e.HasIndex(x => new
            {
                x.PlotSize,
                x.ProjectId,
                x.EffectiveFrom,
            });
        });
        builder.Entity<ArchRequest>(e =>
        {
            e.ToTable("ARCH_REQUEST");
            e.Ignore(x => x.IsClosed);
            e.HasIndex(x => x.RequestNo).IsUnique();
            e.HasIndex(x => new { x.PlotNo, x.Block });
            e.HasIndex(x => x.Status);
            // One open request per plot, also when two people press the button together.
            e.HasIndex(x => x.PlotRef)
                .IsUnique()
                .HasFilter("[STATUS] < 8")
                .HasDatabaseName("UX_ARCH_REQUEST_OPEN_PLOT");
            e.Property(x => x.RequestNo).HasMaxLength(30);
            e.Property(x => x.Cnic).HasMaxLength(20);
            e.Property(x => x.ContactNo).HasMaxLength(30);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne(x => x.CreatedByStaff).WithMany().HasForeignKey(x => x.CreatedByStaffId);
            e.HasOne(x => x.PortalAccount).WithMany().HasForeignKey(x => x.PortalAccountId);
            e.HasMany(x => x.History).WithOne().HasForeignKey(x => x.RequestId);
        });
        builder.Entity<RequestDocument>(e =>
        {
            e.ToTable("ARCH_REQUEST_DOCUMENT");
            e.Property(x => x.Remarks).HasMaxLength(1000);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne(x => x.Request).WithMany(x => x.Documents).HasForeignKey(x => x.RequestId);
            e.HasOne(x => x.CurrentFile).WithMany().HasForeignKey(x => x.CurrentFileId);
            e.HasOne<DocumentType>().WithMany().HasForeignKey(x => x.DocumentTypeId);
        });
        builder.Entity<StoredFile>(e =>
        {
            e.ToTable("ARCH_FILE");
            e.HasOne(x => x.Request).WithMany().HasForeignKey(x => x.RequestId);
            e.HasIndex(x => x.RequestDocumentId);
        });
        builder.Entity<Challan>(e =>
        {
            e.ToTable("ARCH_CHALLAN");
            e.HasIndex(x => x.ChallanNo).IsUnique();
            e.HasIndex(x => x.BankReference).IsUnique().HasFilter("[BANK_REFERENCE] IS NOT NULL");
            // One open challan per request.
            e.HasIndex(x => x.RequestId).IsUnique().HasFilter("[STATUS] = 2").HasDatabaseName("UX_ARCH_CHALLAN_OPEN");
            e.Property(x => x.ChallanNo).HasMaxLength(30);
            e.Property(x => x.BankReference).HasMaxLength(100);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne(x => x.Request).WithMany(x => x.Challans).HasForeignKey(x => x.RequestId);
            e.HasOne(x => x.FeePlan).WithMany().HasForeignKey(x => x.FeePlanId);
        });
        builder.Entity<PortalAccount>(e =>
        {
            e.ToTable("ARCH_PORTAL_ACCOUNT");
            Customer(e);
            e.HasIndex(x => new
                {
                    x.PlotNo,
                    x.Block,
                    x.Cnic,
                })
                .IsUnique();
            e.HasIndex(x => x.UserName).IsUnique().HasFilter("[USER_NAME] IS NOT NULL");
        });
        builder.Entity<SignUp>(e =>
        {
            e.ToTable("ARCH_SIGN_UP");
            Customer(e);
            e.HasIndex(x => x.Status);
            // A waiting sign-up holds its user name. A rejected one gives it back.
            e.HasIndex(x => x.UserName)
                .IsUnique()
                .HasFilter("[STATUS] = 1")
                .HasDatabaseName("UX_ARCH_SIGN_UP_WAITING_NAME");
            e.Property(x => x.Remarks).HasMaxLength(1000);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne(x => x.PortalAccount).WithMany().HasForeignKey(x => x.PortalAccountId);
            e.HasMany(x => x.Files).WithOne().HasForeignKey(x => x.SignUpId);
        });
        builder.Entity<CustomerFile>(e =>
        {
            e.ToTable("ARCH_CUSTOMER_FILE");
            e.HasOne(x => x.PortalAccount).WithMany().HasForeignKey(x => x.PortalAccountId);
        });
        builder.Entity<InspectionStage>(e =>
        {
            e.ToTable("ARCH_INSPECTION_STAGE");
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Scope).HasMaxLength(1000);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.StageId);
        });
        builder.Entity<InspectionStageItem>(e =>
        {
            e.ToTable("ARCH_INSPECTION_STAGE_ITEM");
            e.Property(x => x.Text).HasMaxLength(500);
        });
        builder.Entity<Inspection>(e =>
        {
            e.ToTable("ARCH_INSPECTION");
            e.Ignore(x => x.IsOpen);
            e.Ignore(x => x.HasDecision);
            e.HasIndex(x => x.InspectionNo).IsUnique();
            e.HasIndex(x => x.Status);
            // One open visit per stage of a request.
            e.HasIndex(x => new { x.RequestId, x.StageId })
                .IsUnique()
                .HasFilter("[STATUS] < 3")
                .HasDatabaseName("UX_ARCH_INSPECTION_OPEN");
            e.Property(x => x.InspectionNo).HasMaxLength(30);
            e.Property(x => x.ClientNote).HasMaxLength(2000);
            e.Property(x => x.Observations).HasMaxLength(4000);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne(x => x.Request).WithMany().HasForeignKey(x => x.RequestId);
            e.HasOne(x => x.Stage).WithMany().HasForeignKey(x => x.StageId);
            e.HasOne(x => x.Engineer).WithMany().HasForeignKey(x => x.EngineerId);
            e.HasOne(x => x.Drawing).WithMany().HasForeignKey(x => x.DrawingId);
            e.HasMany(x => x.Checks).WithOne().HasForeignKey(x => x.InspectionId);
            e.HasMany(x => x.Files).WithOne().HasForeignKey(x => x.InspectionId);
        });
        builder.Entity<InspectionCheck>(e =>
        {
            e.ToTable("ARCH_INSPECTION_CHECK");
            e.Property(x => x.Text).HasMaxLength(500);
            e.Property(x => x.Remark).HasMaxLength(1000);
        });
        builder.Entity<AccessCode>(e =>
        {
            e.ToTable("ARCH_ACCESS_CODE");
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => new { x.PortalAccountId, x.CreatedUtc });
        });
        builder.Entity<RequestMessage>(e =>
        {
            e.ToTable("ARCH_MESSAGE");
            e.Property(x => x.Body).HasMaxLength(4000);
            e.HasOne(x => x.Request).WithMany(x => x.Messages).HasForeignKey(x => x.RequestId);
            e.HasOne(x => x.ReplyTo).WithMany().HasForeignKey(x => x.ReplyToId);
            e.HasOne(x => x.Attachment).WithMany().HasForeignKey(x => x.AttachmentId);
        });
        builder.Entity<StatusHistory>(e =>
        {
            e.ToTable("ARCH_STATUS_HISTORY");
            e.Property(x => x.Note).HasMaxLength(1000);
        });
        builder.Entity<Drawing>(e =>
        {
            e.ToTable("ARCH_DRAWING");
            e.HasOne(x => x.Request).WithMany(x => x.Drawings).HasForeignKey(x => x.RequestId);
            e.HasOne(x => x.File).WithMany().HasForeignKey(x => x.FileId);
            e.HasIndex(x => new
                {
                    x.RequestId,
                    x.Title,
                    x.Version,
                })
                .IsUnique();
        });
        builder.Entity<Notification>(e =>
        {
            e.ToTable("ARCH_NOTIFICATION");
            e.Property(x => x.Body).HasMaxLength(500);
            e.HasIndex(x => new { x.StaffUserId, x.ReadUtc });
            e.HasIndex(x => new { x.PortalAccountId, x.ReadUtc });
            e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId);
            e.HasOne<PortalAccount>().WithMany().HasForeignKey(x => x.PortalAccountId);
            e.HasOne<ArchRequest>().WithMany().HasForeignKey(x => x.RequestId);
        });
        builder.Entity<AuditLog>(e =>
        {
            e.ToTable("ARCH_AUDIT_LOG");
            e.Property(x => x.Changes).HasMaxLength(-1);
            e.HasIndex(x => x.AtUtc);
            e.HasIndex(x => new { x.Entity, x.EntityId });
        });

        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                property.SetColumnName(ColumnName(property.Name));
            }
            // Records are kept, never removed by a cascade.
            foreach (var fk in entityType.GetForeignKeys())
            {
                fk.DeleteBehavior = DeleteBehavior.Restrict;
            }
        }
    }

    private static void Customer<T>(EntityTypeBuilder<T> entity)
        where T : CustomerDetails
    {
        entity.Property(x => x.PlotNo).HasMaxLength(50);
        entity.Property(x => x.Block).HasMaxLength(50);
        entity.Property(x => x.Cnic).HasMaxLength(20);
        entity.Property(x => x.ContactNo).HasMaxLength(30);
        entity.Property(x => x.PhoneNo).HasMaxLength(30);
        entity.Property(x => x.RegistrationNo).HasMaxLength(50);
        entity.Property(x => x.UserName).HasMaxLength(50);
        entity.Property(x => x.PasswordHash).HasMaxLength(500);
        entity.Property(x => x.TemporaryAddress).HasMaxLength(500);
        entity.Property(x => x.PermanentAddress).HasMaxLength(500);
    }

    /// <summary>"RatePerSqft" becomes "RATE_PER_SQFT", the style the specification uses.</summary>
    private static string ColumnName(string name)
    {
        var text = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
            {
                text.Append('_');
            }

            text.Append(char.ToUpperInvariant(name[i]));
        }

        return text.ToString();
    }

    public Task<long> NextRequestNumberAsync(CancellationToken ct = default)
    {
        return Database
            .SqlQueryRaw<long>("SELECT NEXT VALUE FOR ARCH_REQUEST_NO_SEQ AS Value")
            .AsAsyncEnumerable()
            .FirstAsync(ct)
            .AsTask();
    }

    public Task<long> NextChallanNumberAsync(CancellationToken ct = default)
    {
        return Database
            .SqlQueryRaw<long>("SELECT NEXT VALUE FOR ARCH_CHALLAN_NO_SEQ AS Value")
            .AsAsyncEnumerable()
            .FirstAsync(ct)
            .AsTask();
    }

    public Task<long> NextInspectionNumberAsync(CancellationToken ct = default)
    {
        return Database
            .SqlQueryRaw<long>("SELECT NEXT VALUE FOR ARCH_INSPECTION_NO_SEQ AS Value")
            .AsAsyncEnumerable()
            .FirstAsync(ct)
            .AsTask();
    }

    // ---- Audit trail ----

    private static readonly HashSet<string> NotAudited =
    [
        nameof(AuditLog),
        nameof(Notification),
        nameof(Domain.Entities.StatusHistory),
    ];
    private static readonly HashSet<string> Secret =
    [
        nameof(StaffUser.PasswordHash),
        nameof(StaffUser.SecurityStamp),
        nameof(AccessCode.CodeHash),
        nameof(StoredFile.StorageKey),
    ];

    /// <summary>Writes the change and its audit rows together: both are saved or neither is.</summary>
    public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        ChangeTracker.DetectChanges();
        var changes = ChangeTracker
            .Entries()
            .Where(e =>
                e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                && !NotAudited.Contains(e.Metadata.ClrType.Name)
            )
            .Select(e => (Entry: e, Log: Describe(e)))
            .ToList();
        if (changes.Count == 0)
        {
            return await base.SaveChangesAsync(ct);
        }

        await using var tx = Database.CurrentTransaction == null ? await Database.BeginTransactionAsync(ct) : null;
        try
        {
            var number = await base.SaveChangesAsync(ct);
            foreach (var (entry, log) in changes)
            {
                // New rows have their key only after the first save.
                log.EntityId = string.Join(
                    ",",
                    entry.Metadata.FindPrimaryKey()!.Properties.Select(p => entry.Property(p.Name).CurrentValue)
                );
                AuditLogs.Add(log);
            }

            await base.SaveChangesAsync(ct);
            if (tx != null)
            {
                await tx.CommitAsync(ct);
            }

            return number;
        }
        catch (DbUpdateException ex)
            when (ex is not DbUpdateConcurrencyException
                && ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 }
            )
        {
            throw new DomainRuleException(
                "Someone else has just saved the same thing. Refresh the page and check before trying again."
            );
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        throw new NotSupportedException("Use SaveChangesAsync, which writes the audit trail.");
    }

    private AuditLog Describe(EntityEntry entry)
    {
        var fields = entry
            .Properties.Where(p =>
                !p.Metadata.IsPrimaryKey()
                && !p.Metadata.IsConcurrencyToken
                && (entry.State != EntityState.Modified || p.IsModified)
            )
            .Where(p =>
                entry.State == EntityState.Modified
                || (entry.State == EntityState.Added ? p.CurrentValue : p.OriginalValue) != null
            )
            .ToDictionary(p => p.Metadata.Name, p => DescribeValue(entry.State, p));
        return new AuditLog
        {
            AtUtc = _time.GetUtcNow().UtcDateTime,
            Actor = _user.Name,
            IpAddress = _user.IpAddress,
            Action = entry.State.ToString(),
            Entity = entry.Metadata.ClrType.Name,
            Changes = JsonSerializer.Serialize(fields),
        };
    }

    private static object? DescribeValue(EntityState state, PropertyEntry property)
    {
        if (Secret.Contains(property.Metadata.Name))
        {
            return "(hidden)";
        }

        if (state == EntityState.Added)
        {
            return Plain(property.CurrentValue);
        }

        if (state == EntityState.Deleted)
        {
            return Plain(property.OriginalValue);
        }

        return new { from = Plain(property.OriginalValue), to = Plain(property.CurrentValue) };
    }

    /// <summary>Statuses are written by name, not by number.</summary>
    private static object? Plain(object? value)
    {
        return value is Enum ? value.ToString() : value;
    }
}
