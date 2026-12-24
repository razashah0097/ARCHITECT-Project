using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Domain.Services;

public record DashboardData(
    int OpenRequests,
    int AwaitingPayment,
    int DocumentsToVerify,
    int WaitingOnCustomer,
    decimal CollectedThisMonth,
    decimal Outstanding,
    IReadOnlyDictionary<RequestStatus, int> ByStatus
);

public class DashboardService
{
    private readonly IPortalDb _db;
    private readonly PortalClock _clock;

    public DashboardService(IPortalDb db, PortalClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<DashboardData> GetAsync(CancellationToken ct = default)
    {
        var byStatus = await _db
            .Requests.GroupBy(r => r.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, ct);

        var monthStart = new DateOnly(_clock.Today.Year, _clock.Today.Month, 1);

        var openRequests = byStatus
            .Where(x => x.Key != RequestStatus.Completed && x.Key != RequestStatus.Cancelled)
            .Sum(x => x.Value);
        var documentsToVerify = await _db.RequestDocuments.CountAsync(
            d =>
                (d.Status == DocumentStatus.Uploaded || d.Status == DocumentStatus.UnderVerification)
                && d.Request!.Status != RequestStatus.Cancelled
                && d.Request.Status != RequestStatus.Completed,
            ct
        );
        var collectedThisMonth = await _db
            .Challans.Where(c => c.Status == PaymentStatus.Paid && c.DepositDate >= monthStart)
            .SumAsync(c => c.Amount, ct);
        var outstanding = await _db
            .Challans.Where(c => c.Status == PaymentStatus.ChallanGenerated)
            .SumAsync(c => c.Amount, ct);

        return new DashboardData(
            OpenRequests: openRequests,
            AwaitingPayment: byStatus.GetValueOrDefault(RequestStatus.AwaitingPayment),
            DocumentsToVerify: documentsToVerify,
            WaitingOnCustomer: byStatus.GetValueOrDefault(RequestStatus.AwaitingCustomer),
            CollectedThisMonth: collectedThisMonth,
            Outstanding: outstanding,
            ByStatus: byStatus
        );
    }
}
