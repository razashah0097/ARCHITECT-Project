using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Domain.Services;

public record FeeQuote(FeePlan Plan, decimal ChargeableArea, decimal Amount, bool MinimumApplied);

public class FeeService
{
    private readonly IPortalDb _db;
    private readonly PortalClock _clock;

    public FeeService(IPortalDb db, PortalClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>Fee = area × share charged × rate, but never below the plan's minimum. Rounded to whole rupees.</summary>
    public static FeeQuote Calculate(FeePlan plan, decimal plotArea, decimal? coveredArea)
    {
        var area = plotArea;
        if (plan.ChargeBasis == ChargeBasis.CoveredArea)
        {
            if (coveredArea == null)
            {
                throw new DomainRuleException(
                    "This fee plan charges on covered area. Enter the covered area on the request first."
                );
            }

            area = coveredArea.Value;
        }

        if (area <= 0)
        {
            throw new DomainRuleException("The area to charge must be more than zero. Check the plot record.");
        }

        var chargeable = Math.Round(area * plan.AreaPercent / 100m, 2, MidpointRounding.AwayFromZero);
        var fee = Math.Round(chargeable * plan.RatePerSqft, 0, MidpointRounding.AwayFromZero);
        if (fee < plan.MinAmount)
        {
            return new FeeQuote(plan, chargeable, plan.MinAmount, MinimumApplied: true);
        }

        return new FeeQuote(plan, chargeable, fee, MinimumApplied: false);
    }

    /// <summary>A plan for the plot's own project wins over a plan for all projects.</summary>
    public async Task<FeePlan?> FindPlanAsync(
        string projectId,
        string plotSize,
        DateOnly on,
        CancellationToken ct = default
    )
    {
        var size = plotSize.Trim();
        return await _db
            .FeePlans.AsNoTracking()
            .Where(p =>
                p.Active
                && p.PlotSize == size
                && (p.ProjectId == projectId || p.ProjectId == null)
                && p.EffectiveFrom <= on
                && (p.EffectiveTo == null || p.EffectiveTo >= on)
            )
            .OrderBy(p => p.ProjectId == null ? 1 : 0)
            .ThenByDescending(p => p.EffectiveFrom)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<FeeQuote> QuoteAsync(ArchRequest request, CancellationToken ct = default)
    {
        var plan = await FindPlanAsync(request.ProjectId, request.PlotSize, _clock.Today, ct);
        if (plan == null)
        {
            throw new DomainRuleException(
                $"No active fee plan covers plot size \"{request.PlotSize}\" in {request.ProjectName}. Add one under Fee plans."
            );
        }

        return Calculate(plan, request.PlotAreaSqft, request.CoveredAreaSqft);
    }

    public async Task SaveAsync(FeePlan input, CancellationToken ct = default)
    {
        input.PlotSize = input.PlotSize.Trim();
        input.ProjectId = string.IsNullOrWhiteSpace(input.ProjectId) ? null : input.ProjectId.Trim();
        if (input.PlotSize.Length == 0)
        {
            throw new DomainRuleException("Enter the plot size.");
        }

        if (input.RatePerSqft <= 0)
        {
            throw new DomainRuleException("The rate per square foot must be more than zero.");
        }

        if (input.MinAmount < 0)
        {
            throw new DomainRuleException("The minimum amount cannot be negative.");
        }

        if (input.AreaPercent is <= 0 or > 1000)
        {
            throw new DomainRuleException("The share of area charged must be between 0 and 1000 percent.");
        }

        if (input.EffectiveTo < input.EffectiveFrom)
        {
            throw new DomainRuleException("The expiry date cannot be before the effective date.");
        }

        if (input.Active)
        {
            var clash = await _db
                .FeePlans.AsNoTracking()
                .FirstOrDefaultAsync(
                    p =>
                        p.PlanId != input.PlanId
                        && p.Active
                        && p.PlotSize == input.PlotSize
                        && p.ProjectId == input.ProjectId
                        && (p.EffectiveTo == null || p.EffectiveTo >= input.EffectiveFrom)
                        && (input.EffectiveTo == null || p.EffectiveFrom <= input.EffectiveTo),
                    ct
                );
            if (clash != null)
            {
                throw new DomainRuleException(
                    $"Plan {clash.PlanId} already covers this project and plot size on some of these dates. Give that plan an expiry date first."
                );
            }
        }

        if (input.PlanId == 0)
        {
            _db.FeePlans.Add(input);
        }
        else
        {
            var plan = await _db.FeePlans.FindAsync([input.PlanId], ct);
            if (plan == null)
            {
                throw new NotFoundException();
            }

            plan.ProjectId = input.ProjectId;
            plan.PlotSize = input.PlotSize;
            plan.RatePerSqft = input.RatePerSqft;
            plan.MinAmount = input.MinAmount;
            plan.ChargeBasis = input.ChargeBasis;
            plan.AreaPercent = input.AreaPercent;
            plan.EffectiveFrom = input.EffectiveFrom;
            plan.EffectiveTo = input.EffectiveTo;
            plan.Active = input.Active;
        }

        await _db.SaveChangesAsync(ct);
    }
}
