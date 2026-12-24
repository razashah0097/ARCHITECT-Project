using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Domain.Services;

public record DashboardData(
    int OpenRequests, int AwaitingPayment, int DocumentsToVerify, int WaitingOnCustomer,
    decimal CollectedThisMonth, decimal Outstanding, IReadOnlyDictionary<RequestStatus, int> ByStatus);

public class DashboardService(IPortalDb db, PortalClock clock)
{
    public async Task<DashboardData> GetAsync(CancellationToken ct = default)
    {
        var byStatus = await db.Requests.GroupBy(r => r.Status).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        int Count(RequestStatus s) => byStatus.GetValueOrDefault(s);
        var monthStart = new DateOnly(clock.Today.Year, clock.Today.Month, 1);
        return new DashboardData(
            byStatus.Where(x => x.Key is not (RequestStatus.Completed or RequestStatus.Cancelled)).Sum(x => x.Value),
            Count(RequestStatus.AwaitingPayment),
            await db.RequestDocuments.CountAsync(d => (d.Status == DocumentStatus.Uploaded || d.Status == DocumentStatus.UnderVerification)
                && d.Request!.Status != RequestStatus.Cancelled && d.Request.Status != RequestStatus.Completed, ct),
            Count(RequestStatus.AwaitingCustomer),
            await db.Challans.Where(c => c.Status == PaymentStatus.Paid && c.DepositDate >= monthStart).SumAsync(c => (decimal?)c.Amount, ct) ?? 0,
            await db.Challans.Where(c => c.Status == PaymentStatus.ChallanGenerated).SumAsync(c => (decimal?)c.Amount, ct) ?? 0,
            byStatus);
    }
}
