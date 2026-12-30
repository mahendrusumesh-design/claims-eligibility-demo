namespace ClaimsEligibility.Core.Domain;

public enum CoverageStatus { Active, Terminated, Suspended }

public enum ClaimStatus { Approved, Denied, Pended }

/// <summary>A health plan product, e.g. a PPO or HMO, with its annual cost-share limits.</summary>
public class Plan
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal AnnualDeductible { get; set; }
    public decimal OutOfPocketMax { get; set; }
    public List<Benefit> Benefits { get; set; } = new();
}

/// <summary>How a plan covers one procedure code.</summary>
public class Benefit
{
    public int Id { get; set; }
    public int PlanId { get; set; }
    public string CptCode { get; set; } = "";
    public bool IsCovered { get; set; }
    public bool RequiresPriorAuth { get; set; }
    public bool DeductibleApplies { get; set; }
    public decimal Copay { get; set; }
    /// <summary>Member's share after deductible and copay, as a percentage (20 = 20%).</summary>
    public decimal CoinsurancePercent { get; set; }
    /// <summary>Maximum paid visits per calendar year, or null for no limit.</summary>
    public int? AnnualVisitLimit { get; set; }
}

/// <summary>Maximum allowed amount the payer reimburses for a procedure code.</summary>
public class FeeScheduleItem
{
    public string CptCode { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal AllowedAmount { get; set; }
}

public class Member
{
    public int Id { get; set; }
    public string MemberNumber { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public DateOnly DateOfBirth { get; set; }
    public int PlanId { get; set; }
    public Plan? Plan { get; set; }
    public DateOnly CoverageStart { get; set; }
    public DateOnly? CoverageEnd { get; set; }
    public CoverageStatus Status { get; set; }

    // Accumulators for the current plan year (calendar year in this demo).
    public decimal DeductibleMet { get; set; }
    public decimal OutOfPocketMet { get; set; }

    /// <summary>SQL Server rowversion: stops two claims updating the same accumulators at once.</summary>
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class Claim
{
    public int Id { get; set; }
    public string ClaimNumber { get; set; } = "";
    public int MemberId { get; set; }
    public Member? Member { get; set; }
    public string ProviderNpi { get; set; } = "";
    public string CptCode { get; set; } = "";
    public DateOnly ServiceDate { get; set; }
    public decimal BilledAmount { get; set; }
    public string? PriorAuthNumber { get; set; }

    public ClaimStatus Status { get; set; }
    public decimal AllowedAmount { get; set; }
    public decimal DeductibleAmount { get; set; }
    public decimal CopayAmount { get; set; }
    public decimal CoinsuranceAmount { get; set; }
    public decimal MemberResponsibility { get; set; }
    public decimal PlanPaid { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
    public List<ClaimAdjustment> Adjustments { get; set; } = new();
}

/// <summary>A reason code attached to a claim decision (X12 CARC codes or an internal pend code).</summary>
public class ClaimAdjustment
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
}
