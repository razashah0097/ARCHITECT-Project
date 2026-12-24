using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Domain.Abstractions;

/// <summary>What the domain layer needs from the database. The DB layer implements it.</summary>
public interface IPortalDb
{
    DbSet<StaffUser> StaffUsers { get; }
    DbSet<DocumentType> DocumentTypes { get; }
    DbSet<FeePlan> FeePlans { get; }
    DbSet<ArchRequest> Requests { get; }
    DbSet<RequestDocument> RequestDocuments { get; }
    DbSet<StoredFile> Files { get; }
    DbSet<Challan> Challans { get; }
    DbSet<PortalAccount> PortalAccounts { get; }
    DbSet<SignUp> SignUps { get; }
    DbSet<CustomerFile> CustomerFiles { get; }
    DbSet<InspectionStage> InspectionStages { get; }
    DbSet<InspectionStageItem> InspectionStageItems { get; }
    DbSet<Inspection> Inspections { get; }
    DbSet<AccessCode> AccessCodes { get; }
    DbSet<RequestMessage> Messages { get; }
    DbSet<StatusHistory> StatusHistory { get; }
    DbSet<Drawing> Drawings { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<AuditLog> AuditLogs { get; }

    Task<long> NextRequestNumberAsync(CancellationToken ct = default);
    Task<long> NextChallanNumberAsync(CancellationToken ct = default);
    Task<long> NextInspectionNumberAsync(CancellationToken ct = default);
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

/// <summary>One row of the VW_ARCH_PLOT_INFO view over MEM_PLOT.</summary>
public record PlotInfo(
    string PlotRef,
    string ProjectId,
    string ProjectName,
    string PlotNo,
    string Block,
    string PlotSize,
    decimal PlotAreaSqft,
    string? PlotCategory,
    string CustomerName,
    string Cnic,
    string? ContactNo
);

/// <summary>Read-only access to the organisation's plot records.</summary>
public interface IPlotDirectory
{
    /// <summary>Exact match on each value given. At least a plot number or a CNIC is needed.</summary>
    Task<IReadOnlyList<PlotInfo>> SearchAsync(
        string? plotNo,
        string? block,
        string? cnic,
        CancellationToken ct = default
    );
    Task<PlotInfo?> FindAsync(string plotRef, CancellationToken ct = default);
}

/// <summary>The plot database could not be reached.</summary>
public class PlotDirectoryUnavailableException(Exception inner)
    : DomainRuleException("The plot records are not available right now. Please try again shortly.")
{
    public Exception Cause { get; } = inner;
}

public interface IFileStore
{
    Task<string> SaveAsync(Stream content, CancellationToken ct = default);
    Stream OpenRead(string storageKey);
    void Delete(string storageKey);
}

public interface ISmsSender
{
    Task SendAsync(string phone, string text, CancellationToken ct = default);
}

public interface ICurrentUser
{
    string Name { get; }
    int? StaffId { get; }
    string? IpAddress { get; }
}

/// <summary>Tells open browsers that something changed.</summary>
public interface IRealtimeNotifier
{
    Task RequestChangedAsync(int requestId, int? portalAccountId, CancellationToken ct = default);
    Task NotifiedAsync(IReadOnlyCollection<int> staffIds, int? portalAccountId, CancellationToken ct = default);
}

/// <summary>A file being uploaded. The stream must be seekable.</summary>
public record UploadedFile(string FileName, Stream Content, long Length);
