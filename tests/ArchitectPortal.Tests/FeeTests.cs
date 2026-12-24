using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using ArchitectPortal.Domain.Services;

namespace ArchitectPortal.Tests;

public class FeeCalculationTests
{
    private static FeePlan Plan(
        decimal rate,
        decimal min,
        ChargeBasis basis = ChargeBasis.PlotArea,
        decimal percent = 100
    )
    {
        return new()
        {
            PlotSize = "x",
            RatePerSqft = rate,
            MinAmount = min,
            ChargeBasis = basis,
            AreaPercent = percent,
        };
    }

    [Fact]
    public void Area_times_rate() => Assert.Equal(22500, FeeService.Calculate(Plan(20, 15000), 1125, null).Amount);

    [Fact]
    public void Minimum_applies_when_fee_is_lower()
    {
        var q = FeeService.Calculate(Plan(10, 15000), 1125, null);
        Assert.Equal(15000, q.Amount);
        Assert.True(q.MinimumApplied);
    }

    [Fact]
    public void Covered_area_is_used_when_the_plan_says_so()
    {
        Assert.Equal(20000, FeeService.Calculate(Plan(10, 0, ChargeBasis.CoveredArea), 1125, 2000).Amount);
    }

    [Fact]
    public void Covered_area_must_be_known()
    {
        Assert.Throws<DomainRuleException>(() =>
            FeeService.Calculate(Plan(10, 0, ChargeBasis.CoveredArea), 1125, null)
        );
    }

    [Fact]
    public void Share_of_area()
    {
        Assert.Equal(6750, FeeService.Calculate(Plan(10, 0, percent: 60), 1125, null).Amount);
    }

    [Fact]
    public void Rounds_to_whole_rupees()
    {
        Assert.Equal(1127, FeeService.Calculate(Plan(1.0014m, 0), 1125, null).Amount);
    }

    [Fact]
    public void Zero_area_is_refused()
    {
        Assert.Throws<DomainRuleException>(() => FeeService.Calculate(Plan(10, 100), 0, null));
    }
}

public class PlotIdentityTests
{
    [Fact]
    public void Cnic_formats_match()
    {
        Assert.Equal(PlotIdentity.Cnic("3520212345671"), PlotIdentity.Cnic(" 35202-1234567-1 "));
    }

    [
        Theory,
        InlineData("A", "A"),
        InlineData(" block a ", "A"),
        InlineData("BLOCK-A", "A"),
        InlineData("Block - A", "A"),
        InlineData("BUILD-A", "BUILD-A"),
        InlineData("Blockade", "BLOCKADE")
    ]
    public void Block_is_found_with_or_without_the_word_block(string typed, string expected)
    {
        Assert.Equal(expected, PlotIdentity.Block(typed));
    }

    [Fact]
    public void Labels_are_readable()
    {
        Assert.Equal("Under verification", DocumentStatus.UnderVerification.Label());
    }
}
