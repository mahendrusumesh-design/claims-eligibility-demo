namespace ClaimsEligibility.Core.Rules;

public sealed record Reason(string Code, string Description);

/// <summary>
/// Claim Adjustment Reason Codes (X12 CARC) used by US payers on remittance advice,
/// plus two internal pend codes. Descriptions are shortened.
/// </summary>
public static class ReasonCodes
{
    public static readonly Reason Deductible = new("1", "Deductible amount");
    public static readonly Reason Coinsurance = new("2", "Coinsurance amount");
    public static readonly Reason Copay = new("3", "Co-payment amount");
    public static readonly Reason Duplicate = new("18", "Exact duplicate claim/service");
    public static readonly Reason BeforeCoverage = new("26", "Expenses incurred prior to coverage");
    public static readonly Reason AfterCoverage = new("27", "Expenses incurred after coverage terminated");
    public static readonly Reason OverFeeSchedule = new("45", "Charge exceeds fee schedule/maximum allowable");
    public static readonly Reason VisitLimitReached = new("119", "Benefit maximum for this time period has been reached");
    public static readonly Reason InvalidProcedure = new("181", "Procedure code was invalid on the date of service");
    public static readonly Reason NoPriorAuth = new("197", "Precertification/authorization absent");
    public static readonly Reason NotCovered = new("204", "Service not covered under the patient's current benefit plan");

    public static readonly Reason PendSuspended = new("PEND-COV", "Coverage suspended; held for eligibility review");
    public static readonly Reason PendHighDollar = new("PEND-HIGH", "High-dollar claim held for clinical review");
}
