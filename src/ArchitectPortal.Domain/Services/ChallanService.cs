using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Domain.Services;

public class ChallanService(
    IPortalDb db, FeeService fees, RequestService requests, NotificationService notify,
    PortalClock clock, ICurrentUser user, IOptions<PortalOptions> options)
{
    public async Task<Challan> GenerateAsync(int requestId, CancellationToken ct = default)
    {
        var r = await requests.OpenRequestAsync(requestId, ct);
        if (r.PaymentStatus == PaymentStatus.Paid) throw new DomainRuleException("This request is already paid.");
        if (await db.Challans.AnyAsync(c => c.RequestId == r.Id && c.Status == PaymentStatus.ChallanGenerated, ct))
            throw new DomainRuleException("A challan is already open for this request. Cancel it before generating another.");

        var quote = await fees.QuoteAsync(r, ct);
        var challan = new Challan
        {
            ChallanNo = $"ACH-{clock.Today.Year}-{await db.NextChallanNumberAsync(ct):D6}",
            RequestId = r.Id, FeePlanId = quote.Plan.PlanId, ChargeableAreaSqft = quote.ChargeableArea,
            RatePerSqft = quote.Plan.RatePerSqft, Amount = quote.Amount, IssueDate = clock.Today,
            DueDate = clock.Today.AddDays(options.Value.ChallanDueDays), CreatedUtc = clock.UtcNow
        };
        db.Challans.Add(challan);
        r.PaymentStatus = PaymentStatus.ChallanGenerated;
        requests.MarkMissing(r);
        if (r.Status == RequestStatus.RequestGenerated) requests.SetStatus(r, RequestStatus.AwaitingPayment, $"Challan {challan.ChallanNo}");
        await notify.StaffAsync(r, $"Challan {challan.ChallanNo} generated", $"{r.CustomerName}, plot {r.PlotNo} block {r.Block}", ct, StaffRole.AccountsDepartment);
        await notify.SaveAndPublishAsync(r, ct);
        return challan;
    }

    /// <summary>
    /// Records a deposit that Accounts has checked against the bank. An expired challan is accepted if the
    /// customer deposited on or before the due date.
    /// </summary>
    public async Task VerifyPaymentAsync(int challanId, DateOnly depositDate, decimal amount, string bankReference, CancellationToken ct = default)
    {
        var c = await db.Challans.FirstOrDefaultAsync(x => x.Id == challanId, ct) ?? throw new NotFoundException();
        var r = await requests.OpenRequestAsync(c.RequestId, ct);
        bankReference = (bankReference ?? "").Trim().ToUpperInvariant();

        if (c.Status is not (PaymentStatus.ChallanGenerated or PaymentStatus.Expired))
            throw new DomainRuleException($"This challan is {c.Status.Label().ToLowerInvariant()}.");
        if (r.PaymentStatus == PaymentStatus.Paid) throw new DomainRuleException("This request is already paid.");
        if (bankReference.Length == 0) throw new DomainRuleException("Enter the bank reference.");
        if (amount != c.Amount) throw new DomainRuleException($"The deposit must equal the challan amount, {options.Value.Currency} {c.Amount:N0}.");
        if (depositDate > clock.Today) throw new DomainRuleException("The deposit date cannot be in the future.");
        if (depositDate < c.IssueDate) throw new DomainRuleException("The deposit date is before the challan was issued.");
        if (depositDate > c.DueDate) throw new DomainRuleException("The deposit was made after the due date. Generate a new challan.");
        var used = await db.Challans.Where(x => x.BankReference == bankReference).Select(x => x.ChallanNo).FirstOrDefaultAsync(ct);
        if (used != null) throw new DomainRuleException($"That bank reference is already recorded against challan {used}.");

        foreach (var other in await db.Challans.Where(x => x.RequestId == r.Id && x.Id != c.Id && x.Status == PaymentStatus.ChallanGenerated).ToListAsync(ct))
        {
            other.Status = PaymentStatus.Cancelled;
            other.CancelReason = $"Paid on challan {c.ChallanNo}";
        }
        c.Status = PaymentStatus.Paid;
        c.DepositDate = depositDate;
        c.BankReference = bankReference;
        c.VerifiedBy = user.Name;
        c.VerifiedUtc = clock.UtcNow;
        r.PaymentStatus = PaymentStatus.Paid;

        if (r.PortalAccountId == null)
        {
            var account = await db.PortalAccounts.FirstOrDefaultAsync(a => a.PlotNo == r.PlotNo && a.Block == r.Block && a.Cnic == r.Cnic, ct);
            if (account == null)
            {
                account = new PortalAccount
                {
                    PlotNo = r.PlotNo, Block = r.Block, Cnic = r.Cnic, CustomerName = r.CustomerName,
                    ContactNo = r.ContactNo, EligibleUtc = clock.UtcNow
                };
                db.PortalAccounts.Add(account);
                await db.SaveChangesAsync(ct);
            }
            r.PortalAccountId = account.Id;
        }
        requests.SetStatus(r, RequestStatus.PaymentVerified, $"Challan {c.ChallanNo}");
        var missing = r.Documents.Where(d => d.Status is DocumentStatus.Pending or DocumentStatus.Rejected).Select(d => d.Name).ToList();
        if (missing.Count > 0)
        {
            notify.Customer(r, "Documents needed", string.Join(", ", missing));
            if (r.Documents.Any(RequestService.OwedByCustomer)) requests.WaitForCustomer(r);
        }
        await notify.StaffAsync(r, $"{r.RequestNo}: payment verified", $"{r.CustomerName} can now use the portal.", ct, StaffRole.ArchitectDepartment);
        await notify.SaveAndPublishAsync(r, ct);
    }

    public async Task CancelAsync(int challanId, string? reason, CancellationToken ct = default)
    {
        var c = await db.Challans.FirstOrDefaultAsync(x => x.Id == challanId, ct) ?? throw new NotFoundException();
        var r = await requests.OpenRequestAsync(c.RequestId, ct);
        if (c.Status != PaymentStatus.ChallanGenerated) throw new DomainRuleException("Only an open challan can be cancelled.");
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainRuleException("Give a reason for cancelling the challan.");
        c.Status = PaymentStatus.Cancelled;
        c.CancelReason = reason.Trim();
        r.PaymentStatus = PaymentStatus.Cancelled;
        await notify.SaveAndPublishAsync(r, ct);
    }

    public async Task<int> ExpireOverdueAsync(CancellationToken ct = default)
    {
        var today = clock.Today;
        var overdue = await db.Challans.Include(c => c.Request)
            .Where(c => c.Status == PaymentStatus.ChallanGenerated && c.DueDate < today).ToListAsync(ct);
        foreach (var c in overdue)
        {
            c.Status = PaymentStatus.Expired;
            c.Request!.PaymentStatus = PaymentStatus.Expired;
            notify.Customer(c.Request, $"Challan {c.ChallanNo} has expired", "Contact the department for a new challan.");
            await notify.StaffAsync(c.Request, $"Challan {c.ChallanNo} expired", $"{c.Request.CustomerName}, {c.Request.RequestNo}", ct, StaffRole.ArchitectDepartment);
            await notify.SaveAndPublishAsync(c.Request, ct);
        }
        return overdue.Count;
    }
}
