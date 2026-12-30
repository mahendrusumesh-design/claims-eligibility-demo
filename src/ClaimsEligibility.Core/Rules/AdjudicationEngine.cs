using ClaimsEligibility.Core.Domain;

namespace ClaimsEligibility.Core.Rules;

public sealed record CostShare(
    decimal Allowed,
    decimal Deductible,
    decimal Copay,
    decimal Coinsurance,
    decimal MemberPays,
    decimal PlanPays)
{
    public static readonly CostShare None = new(0, 0, 0, 0, 0, 0);
}

/// <summary>Everything the engine needs to decide one claim. Loaded by the caller, so the engine stays pure and testable.</summary>
public sealed record AdjudicationInput(
    Member Member,
    Plan Plan,
    FeeScheduleItem? Fee,
    string CptCode,
    DateOnly ServiceDate,
    decimal BilledAmount,
    string? PriorAuthNumber,
    int VisitsUsedThisYear,
    bool IsDuplicate);

public sealed record AdjudicationResult(ClaimStatus Status, IReadOnlyList<Reason> Reasons, CostShare CostShare);

public sealed record EligibilityResult(
    bool IsEligible,
    bool CoverageActive,
    bool? IsCovered,
    bool? RequiresPriorAuth,
    int? VisitsRemaining,
    decimal DeductibleRemaining,
    decimal OutOfPocketRemaining,
    CostShare? Estimate,
    IReadOnlyList<Reason> Issues);

/// <summary>
/// Claims adjudication rules: coverage dates, duplicates, benefit coverage, prior authorization,
/// visit limits, then pricing (allowed amount, deductible, copay, coinsurance, out-of-pocket max).
/// </summary>
public static class AdjudicationEngine
{
    public const decimal HighDollarThreshold = 10_000m;

    public static AdjudicationResult Adjudicate(AdjudicationInput input)
    {
        if (input.Fee is null)
            return Deny(ReasonCodes.InvalidProcedure);

        var coverage = CheckCoverage(input.Member, input.ServiceDate);
        if (coverage is not null)
            return coverage == ReasonCodes.PendSuspended ? Pend(coverage) : Deny(coverage);

        if (input.IsDuplicate)
            return Deny(ReasonCodes.Duplicate);

        var benefit = FindBenefit(input.Plan, input.CptCode);
        if (benefit is null || !benefit.IsCovered)
            return Deny(ReasonCodes.NotCovered);

        if (benefit.RequiresPriorAuth && string.IsNullOrWhiteSpace(input.PriorAuthNumber))
            return Deny(ReasonCodes.NoPriorAuth);

        if (benefit.AnnualVisitLimit is int limit && input.VisitsUsedThisYear >= limit)
            return Deny(ReasonCodes.VisitLimitReached);

        if (input.BilledAmount > HighDollarThreshold)
            return Pend(ReasonCodes.PendHighDollar);

        var cost = Price(input.Member, input.Plan, benefit, input.Fee, input.BilledAmount);

        var reasons = new List<Reason>();
        if (input.BilledAmount > input.Fee.AllowedAmount) reasons.Add(ReasonCodes.OverFeeSchedule);
        if (cost.Deductible > 0) reasons.Add(ReasonCodes.Deductible);
        if (cost.Copay > 0) reasons.Add(ReasonCodes.Copay);
        if (cost.Coinsurance > 0) reasons.Add(ReasonCodes.Coinsurance);

        return new AdjudicationResult(ClaimStatus.Approved, reasons, cost);
    }

    /// <summary>Real-time eligibility and benefits check, like an X12 270/271, with a cost estimate when a procedure is given.</summary>
    public static EligibilityResult CheckEligibility(
        Member member, Plan plan, DateOnly serviceDate, string? cptCode, FeeScheduleItem? fee, int visitsUsedThisYear)
    {
        var issues = new List<Reason>();
        var coverageIssue = CheckCoverage(member, serviceDate);
        if (coverageIssue is not null) issues.Add(coverageIssue);

        var deductibleRemaining = Math.Max(0, plan.AnnualDeductible - member.DeductibleMet);
        var oopRemaining = Math.Max(0, plan.OutOfPocketMax - member.OutOfPocketMet);

        if (string.IsNullOrWhiteSpace(cptCode))
            return new EligibilityResult(coverageIssue is null, coverageIssue is null, null, null, null,
                deductibleRemaining, oopRemaining, null, issues);

        if (fee is null)
        {
            issues.Add(ReasonCodes.InvalidProcedure);
            return new EligibilityResult(false, coverageIssue is null, null, null, null,
                deductibleRemaining, oopRemaining, null, issues);
        }

        var benefit = FindBenefit(plan, cptCode);
        var covered = benefit is { IsCovered: true };
        if (!covered) issues.Add(ReasonCodes.NotCovered);

        int? visitsRemaining = benefit?.AnnualVisitLimit is int limit ? Math.Max(0, limit - visitsUsedThisYear) : null;
        if (visitsRemaining == 0) issues.Add(ReasonCodes.VisitLimitReached);

        var estimate = covered ? Price(member, plan, benefit!, fee, fee.AllowedAmount) : null;
        var eligible = coverageIssue is null && covered && visitsRemaining != 0;

        return new EligibilityResult(eligible, coverageIssue is null, covered, benefit?.RequiresPriorAuth,
            visitsRemaining, deductibleRemaining, oopRemaining, eligible ? estimate : null, issues);
    }

    /// <summary>Returns a reason when the member has no usable coverage on the date, else null.</summary>
    public static Reason? CheckCoverage(Member member, DateOnly serviceDate)
    {
        if (serviceDate < member.CoverageStart) return ReasonCodes.BeforeCoverage;
        if (member.CoverageEnd is DateOnly end && serviceDate > end) return ReasonCodes.AfterCoverage;
        if (member.Status == CoverageStatus.Terminated && member.CoverageEnd is null) return ReasonCodes.AfterCoverage;
        if (member.Status == CoverageStatus.Suspended) return ReasonCodes.PendSuspended;
        return null;
    }

    /// <summary>
    /// Splits the allowed amount between member and plan. Order: deductible, then copay, then coinsurance
    /// on what is left. The member's total is capped at their remaining out-of-pocket maximum.
    /// </summary>
    public static CostShare Price(Member member, Plan plan, Benefit benefit, FeeScheduleItem fee, decimal billed)
    {
        var allowed = Math.Min(billed, fee.AllowedAmount);

        var deductibleRemaining = benefit.DeductibleApplies ? Math.Max(0, plan.AnnualDeductible - member.DeductibleMet) : 0;
        var deductible = Math.Min(allowed, deductibleRemaining);
        var afterDeductible = allowed - deductible;

        var copay = Math.Min(benefit.Copay, afterDeductible);
        var afterCopay = afterDeductible - copay;

        var coinsurance = Math.Round(afterCopay * benefit.CoinsurancePercent / 100m, 2, MidpointRounding.AwayFromZero);

        // Cap at out-of-pocket max, consuming deductible first, then copay, then coinsurance.
        var capLeft = Math.Max(0, plan.OutOfPocketMax - member.OutOfPocketMet);
        deductible = Take(ref capLeft, deductible);
        copay = Take(ref capLeft, copay);
        coinsurance = Take(ref capLeft, coinsurance);

        var memberPays = deductible + copay + coinsurance;
        return new CostShare(allowed, deductible, copay, coinsurance, memberPays, allowed - memberPays);
    }

    private static decimal Take(ref decimal capLeft, decimal amount)
    {
        var taken = Math.Min(capLeft, amount);
        capLeft -= taken;
        return taken;
    }

    private static Benefit? FindBenefit(Plan plan, string cptCode) =>
        plan.Benefits.FirstOrDefault(b => b.CptCode == cptCode);

    private static AdjudicationResult Deny(Reason reason) => new(ClaimStatus.Denied, new[] { reason }, CostShare.None);
    private static AdjudicationResult Pend(Reason reason) => new(ClaimStatus.Pended, new[] { reason }, CostShare.None);
}
