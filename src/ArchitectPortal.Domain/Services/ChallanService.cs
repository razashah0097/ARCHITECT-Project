using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Domain.Services;

public class ChallanService
{
    private readonly IPortalDb _db;
    private readonly FeeService _fees;
    private readonly RequestService _requests;
    private readonly NotificationService _notify;
    private readonly PortalClock _clock;
    private readonly ICurrentUser _user;
    private readonly IOptions<PortalOptions> _options;

    public ChallanService(
        IPortalDb db,
        FeeService fees,
        RequestService requests,
        NotificationService notify,
        PortalClock clock,
        ICurrentUser user,
        IOptions<PortalOptions> options
    )
    {
        _db = db;
        _fees = fees;
        _requests = requests;
        _notify = notify;
        _clock = clock;
        _user = user;
        _options = options;
    }

    public async Task<Challan> GenerateAsync(int requestId, CancellationToken ct = default)
    {
        var request = await _requests.OpenRequestAsync(requestId, ct);
        if (request.PaymentStatus == PaymentStatus.Paid)
        {
            throw new DomainRuleException("This request is already paid.");
        }

        if (
            await _db.Challans.AnyAsync(
                c => c.RequestId == request.Id && c.Status == PaymentStatus.ChallanGenerated,
                ct
            )
        )
        {
            throw new DomainRuleException(
                "A challan is already open for this request. Cancel it before generating another."
            );
        }

        var quote = await _fees.QuoteAsync(request, ct);
        var challan = new Challan
        {
            ChallanNo = $"ACH-{_clock.Today.Year}-{await _db.NextChallanNumberAsync(ct):D6}",
            RequestId = request.Id,
            FeePlanId = quote.Plan.PlanId,
            ChargeableAreaSqft = quote.ChargeableArea,
            RatePerSqft = quote.Plan.RatePerSqft,
            Amount = quote.Amount,
            IssueDate = _clock.Today,
            DueDate = _clock.Today.AddDays(_options.Value.ChallanDueDays),
            CreatedUtc = _clock.UtcNow,
        };
        _db.Challans.Add(challan);
        request.PaymentStatus = PaymentStatus.ChallanGenerated;
        _requests.MarkMissing(request);
        if (request.Status == RequestStatus.RequestGenerated)
        {
            _requests.SetStatus(request, RequestStatus.AwaitingPayment, $"Challan {challan.ChallanNo}");
        }

        await _notify.StaffAsync(
            request,
            $"Challan {challan.ChallanNo} generated",
            $"{request.CustomerName}, plot {request.PlotNo} block {request.Block}",
            ct,
            StaffRole.AccountsDepartment
        );
        await _notify.SaveAndPublishAsync(request, ct);
        return challan;
    }

    /// <summary>
    /// Records a deposit that Accounts has checked against the bank. An expired challan is accepted if the
    /// customer deposited on or before the due date.
    /// </summary>
    public async Task VerifyPaymentAsync(
        int challanId,
        DateOnly depositDate,
        decimal amount,
        string bankReference,
        CancellationToken ct = default
    )
    {
        var challan = await _db.Challans.FirstOrDefaultAsync(x => x.Id == challanId, ct);
        if (challan == null)
        {
            throw new NotFoundException();
        }

        var request = await _requests.OpenRequestAsync(challan.RequestId, ct);
        bankReference = (bankReference ?? "").Trim().ToUpperInvariant();

        if (challan.Status is not (PaymentStatus.ChallanGenerated or PaymentStatus.Expired))
        {
            throw new DomainRuleException($"This challan is {challan.Status.Label().ToLowerInvariant()}.");
        }

        if (request.PaymentStatus == PaymentStatus.Paid)
        {
            throw new DomainRuleException("This request is already paid.");
        }

        if (bankReference.Length == 0)
        {
            throw new DomainRuleException("Enter the bank reference.");
        }

        if (amount != challan.Amount)
        {
            throw new DomainRuleException(
                $"The deposit must equal the challan amount, {_options.Value.Currency} {challan.Amount:N0}."
            );
        }

        if (depositDate > _clock.Today)
        {
            throw new DomainRuleException("The deposit date cannot be in the future.");
        }

        if (depositDate < challan.IssueDate)
        {
            throw new DomainRuleException("The deposit date is before the challan was issued.");
        }

        if (depositDate > challan.DueDate)
        {
            throw new DomainRuleException("The deposit was made after the due date. Generate a new challan.");
        }

        var used = await _db
            .Challans.Where(x => x.BankReference == bankReference)
            .Select(x => x.ChallanNo)
            .FirstOrDefaultAsync(ct);
        if (used != null)
        {
            throw new DomainRuleException($"That bank reference is already recorded against challan {used}.");
        }

        foreach (
            var other in await _db
                .Challans.Where(x =>
                    x.RequestId == request.Id && x.Id != challan.Id && x.Status == PaymentStatus.ChallanGenerated
                )
                .ToListAsync(ct)
        )
        {
            other.Status = PaymentStatus.Cancelled;
            other.CancelReason = $"Paid on challan {challan.ChallanNo}";
        }

        challan.Status = PaymentStatus.Paid;
        challan.DepositDate = depositDate;
        challan.BankReference = bankReference;
        challan.VerifiedBy = _user.Name;
        challan.VerifiedUtc = _clock.UtcNow;
        request.PaymentStatus = PaymentStatus.Paid;

        if (request.PortalAccountId == null)
        {
            var account = await _db.PortalAccounts.FirstOrDefaultAsync(
                a => a.PlotNo == request.PlotNo && a.Block == request.Block && a.Cnic == request.Cnic,
                ct
            );
            if (account == null)
            {
                account = new PortalAccount
                {
                    PlotNo = request.PlotNo,
                    Block = request.Block,
                    Cnic = request.Cnic,
                    CustomerName = request.CustomerName,
                    ContactNo = request.ContactNo,
                    EligibleUtc = _clock.UtcNow,
                };
                _db.PortalAccounts.Add(account);
                await _db.SaveChangesAsync(ct);
            }

            request.PortalAccountId = account.Id;
        }

        _requests.SetStatus(request, RequestStatus.PaymentVerified, $"Challan {challan.ChallanNo}");
        var missing = request
            .Documents.Where(d => d.Status is DocumentStatus.Pending or DocumentStatus.Rejected)
            .Select(d => d.Name)
            .ToList();
        if (missing.Count > 0)
        {
            _notify.Customer(request, "Documents needed", string.Join(", ", missing));
            if (request.Documents.Any(RequestService.OwedByCustomer))
            {
                _requests.WaitForCustomer(request);
            }
        }

        await _notify.StaffAsync(
            request,
            $"{request.RequestNo}: payment verified",
            $"{request.CustomerName} can now use the portal.",
            ct,
            StaffRole.ArchitectDepartment
        );
        await _notify.SaveAndPublishAsync(request, ct);
    }

    public async Task CancelAsync(int challanId, string? reason, CancellationToken ct = default)
    {
        var challan = await _db.Challans.FirstOrDefaultAsync(x => x.Id == challanId, ct);
        if (challan == null)
        {
            throw new NotFoundException();
        }

        var request = await _requests.OpenRequestAsync(challan.RequestId, ct);
        if (challan.Status != PaymentStatus.ChallanGenerated)
        {
            throw new DomainRuleException("Only an open challan can be cancelled.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainRuleException("Give a reason for cancelling the challan.");
        }

        challan.Status = PaymentStatus.Cancelled;
        challan.CancelReason = reason.Trim();
        request.PaymentStatus = PaymentStatus.Cancelled;
        await _notify.SaveAndPublishAsync(request, ct);
    }

    public async Task<int> ExpireOverdueAsync(CancellationToken ct = default)
    {
        var today = _clock.Today;
        var overdue = await _db
            .Challans.Include(c => c.Request)
            .Where(c => c.Status == PaymentStatus.ChallanGenerated && c.DueDate < today)
            .ToListAsync(ct);
        foreach (var challan in overdue)
        {
            challan.Status = PaymentStatus.Expired;
            challan.Request!.PaymentStatus = PaymentStatus.Expired;
            _notify.Customer(
                challan.Request,
                $"Challan {challan.ChallanNo} has expired",
                "Contact the department for a new challan."
            );
            await _notify.StaffAsync(
                challan.Request,
                $"Challan {challan.ChallanNo} expired",
                $"{challan.Request.CustomerName}, {challan.Request.RequestNo}",
                ct,
                StaffRole.ArchitectDepartment
            );
            await _notify.SaveAndPublishAsync(challan.Request, ct);
        }

        return overdue.Count;
    }
}
