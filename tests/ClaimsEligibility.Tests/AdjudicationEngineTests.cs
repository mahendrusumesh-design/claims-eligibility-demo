using ClaimsEligibility.Core.Domain;
using ClaimsEligibility.Core.Rules;

namespace ClaimsEligibility.Tests;

public class AdjudicationEngineTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    private static Plan Ppo() => new()
    {
        Code = "PPO", AnnualDeductible = 1500, OutOfPocketMax = 6000,
        Benefits =
        {
            new() { CptCode = "99213", IsCovered = true, Copay = 30 },
            new() { CptCode = "70551", IsCovered = true, DeductibleApplies = true, CoinsurancePercent = 20, RequiresPriorAuth = true },
            new() { CptCode = "97110", IsCovered = true, Copay = 40, AnnualVisitLimit = 12 },
            new() { CptCode = "80053", IsCovered = true, DeductibleApplies = true, CoinsurancePercent = 10 },
            new() { CptCode = "11950", IsCovered = false },
        }
    };

    private static Member ActiveMember(decimal deductibleMet = 0, decimal oopMet = 0) => new()
    {
        MemberNumber = "MBR-1", CoverageStart = new(2026, 1, 1), Status = CoverageStatus.Active,
        DeductibleMet = deductibleMet, OutOfPocketMet = oopMet
    };

    private static readonly Dictionary<string, FeeScheduleItem> Fees = new()
    {
        ["99213"] = new() { CptCode = "99213", AllowedAmount = 110 },
        ["70551"] = new() { CptCode = "70551", AllowedAmount = 520 },
        ["97110"] = new() { CptCode = "97110", AllowedAmount = 45 },
        ["80053"] = new() { CptCode = "80053", AllowedAmount = 18 },
        ["11950"] = new() { CptCode = "11950", AllowedAmount = 350 },
    };

    private static AdjudicationResult Run(
        string cpt, decimal billed, Member? member = null, string? auth = null, int visits = 0, bool duplicate = false, DateOnly? date = null) =>
        AdjudicationEngine.Adjudicate(new AdjudicationInput(
            member ?? ActiveMember(), Ppo(), Fees.GetValueOrDefault(cpt), cpt, date ?? Today, billed, auth, visits, duplicate));

    [Fact]
    public void Office_visit_applies_copay_and_cuts_billed_to_fee_schedule()
    {
        var r = Run("99213", billed: 150);

        Assert.Equal(ClaimStatus.Approved, r.Status);
        Assert.Equal(new CostShare(110, 0, 30, 0, 30, 80), r.CostShare);
        Assert.Contains(ReasonCodes.OverFeeSchedule, r.Reasons);
        Assert.Contains(ReasonCodes.Copay, r.Reasons);
    }

    [Fact]
    public void Deductible_is_taken_first_then_coinsurance_on_the_rest()
    {
        // 520 allowed, 1,400 of 1,500 deductible already met: 100 deductible, then 20% of 420 = 84.
        var r = Run("70551", billed: 520, member: ActiveMember(deductibleMet: 1400), auth: "PA-1");

        Assert.Equal(ClaimStatus.Approved, r.Status);
        Assert.Equal(new CostShare(520, 100, 0, 84, 184, 336), r.CostShare);
        Assert.DoesNotContain(ReasonCodes.OverFeeSchedule, r.Reasons);
    }

    [Fact]
    public void Member_share_is_capped_at_remaining_out_of_pocket_max()
    {
        // Deductible met, only 50 left before the 6,000 out-of-pocket max.
        var r = Run("70551", billed: 520, member: ActiveMember(deductibleMet: 1500, oopMet: 5950), auth: "PA-1");

        Assert.Equal(50, r.CostShare.MemberPays);
        Assert.Equal(470, r.CostShare.PlanPays);
    }

    [Fact]
    public void Coinsurance_rounds_to_cents()
    {
        // 18 allowed, deductible met, 10% coinsurance = 1.80
        var r = Run("80053", billed: 18, member: ActiveMember(deductibleMet: 1500));
        Assert.Equal(1.80m, r.CostShare.Coinsurance);
        Assert.Equal(16.20m, r.CostShare.PlanPays);
    }

    [Fact]
    public void Service_before_coverage_starts_is_denied_26()
    {
        var r = Run("99213", 110, date: new DateOnly(2025, 12, 31));
        AssertDenied(r, ReasonCodes.BeforeCoverage);
    }

    [Fact]
    public void Service_after_coverage_ends_is_denied_27()
    {
        var member = ActiveMember();
        member.CoverageEnd = new DateOnly(2026, 5, 31);
        member.Status = CoverageStatus.Terminated;
        AssertDenied(Run("99213", 110, member), ReasonCodes.AfterCoverage);
    }

    [Fact]
    public void Suspended_coverage_is_pended_not_denied()
    {
        var member = ActiveMember();
        member.Status = CoverageStatus.Suspended;
        var r = Run("99213", 110, member);

        Assert.Equal(ClaimStatus.Pended, r.Status);
        Assert.Equal(ReasonCodes.PendSuspended, Assert.Single(r.Reasons));
    }

    [Fact]
    public void Duplicate_claim_is_denied_18() => AssertDenied(Run("99213", 110, duplicate: true), ReasonCodes.Duplicate);

    [Fact]
    public void Non_covered_service_is_denied_204() => AssertDenied(Run("11950", 350), ReasonCodes.NotCovered);

    [Fact]
    public void Unknown_procedure_code_is_denied_181() => AssertDenied(Run("12345", 100), ReasonCodes.InvalidProcedure);

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Mri_without_prior_auth_is_denied_197(string? auth) =>
        AssertDenied(Run("70551", 520, auth: auth), ReasonCodes.NoPriorAuth);

    [Fact]
    public void Visit_limit_reached_is_denied_119()
    {
        AssertDenied(Run("97110", 45, visits: 12), ReasonCodes.VisitLimitReached);
        Assert.Equal(ClaimStatus.Approved, Run("97110", 45, visits: 11).Status);
    }

    [Fact]
    public void High_dollar_claim_is_pended_for_review()
    {
        var r = Run("99213", 10_000.01m);
        Assert.Equal(ClaimStatus.Pended, r.Status);
        Assert.Equal(ReasonCodes.PendHighDollar, Assert.Single(r.Reasons));
    }

    [Fact]
    public void Eligibility_check_returns_estimate_and_visits_left()
    {
        var r = AdjudicationEngine.CheckEligibility(ActiveMember(), Ppo(), Today, "97110", Fees["97110"], visitsUsedThisYear: 10);

        Assert.True(r.IsEligible);
        Assert.Equal(2, r.VisitsRemaining);
        Assert.Equal(40, r.Estimate!.MemberPays);
        Assert.Equal(1500, r.DeductibleRemaining);
    }

    [Fact]
    public void Eligibility_check_flags_inactive_coverage()
    {
        var r = AdjudicationEngine.CheckEligibility(ActiveMember(), Ppo(), new DateOnly(2025, 6, 1), null, null, 0);

        Assert.False(r.IsEligible);
        Assert.False(r.CoverageActive);
        Assert.Equal(ReasonCodes.BeforeCoverage, Assert.Single(r.Issues));
    }

    private static void AssertDenied(AdjudicationResult r, Reason expected)
    {
        Assert.Equal(ClaimStatus.Denied, r.Status);
        Assert.Equal(expected, Assert.Single(r.Reasons));
        Assert.Equal(CostShare.None, r.CostShare);
    }
}

public class NpiValidatorTests
{
    [Theory]
    [InlineData("1234567893", true)]   // CMS published example
    [InlineData("1245319599", true)]
    [InlineData("1234567890", false)]  // wrong check digit
    [InlineData("123456789", false)]   // too short
    [InlineData("12345678a3", false)]
    [InlineData(null, false)]
    public void Validates_npi_check_digit(string? npi, bool expected) => Assert.Equal(expected, NpiValidator.IsValid(npi));
}
