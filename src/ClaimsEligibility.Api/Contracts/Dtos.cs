using System.ComponentModel.DataAnnotations;
using ClaimsEligibility.Core.Domain;
using ClaimsEligibility.Core.Rules;

namespace ClaimsEligibility.Api.Contracts;

public record TokenRequest([Required] string Username, [Required] string Password);

public record TokenResponse(string AccessToken, DateTime ExpiresAtUtc);

public record MemberDto(
    string MemberNumber, string FirstName, string LastName, DateOnly DateOfBirth,
    string PlanCode, string PlanName, DateOnly CoverageStart, DateOnly? CoverageEnd, CoverageStatus Status,
    decimal AnnualDeductible, decimal DeductibleMet, decimal OutOfPocketMax, decimal OutOfPocketMet)
{
    public static MemberDto From(Member m) => new(
        m.MemberNumber, m.FirstName, m.LastName, m.DateOfBirth, m.Plan!.Code, m.Plan.Name,
        m.CoverageStart, m.CoverageEnd, m.Status, m.Plan.AnnualDeductible, m.DeductibleMet,
        m.Plan.OutOfPocketMax, m.OutOfPocketMet);
}

public record ProcedureDto(string CptCode, string Description, decimal AllowedAmount);

public record EligibilityResponse(
    MemberDto Member, DateOnly ServiceDate, ProcedureDto? Procedure,
    bool IsEligible, bool CoverageActive, bool? IsCovered, bool? RequiresPriorAuth, int? VisitsRemaining,
    decimal DeductibleRemaining, decimal OutOfPocketRemaining, CostShare? Estimate, IReadOnlyList<Reason> Issues);

public class SubmitClaimRequest
{
    [Required, StringLength(20)]
    public string MemberNumber { get; set; } = "";

    [Required, RegularExpression(@"^\d{10}$", ErrorMessage = "NPI must be 10 digits.")]
    public string ProviderNpi { get; set; } = "";

    [Required, RegularExpression(@"^\d{5}$", ErrorMessage = "CPT code must be 5 digits.")]
    public string CptCode { get; set; } = "";

    [Required]
    public DateOnly ServiceDate { get; set; }

    [Range(0.01, 1_000_000)]
    public decimal BilledAmount { get; set; }

    [StringLength(30)]
    public string? PriorAuthNumber { get; set; }
}

public record ClaimDto(
    string ClaimNumber, string MemberNumber, string ProviderNpi, string CptCode, DateOnly ServiceDate,
    decimal BilledAmount, string? PriorAuthNumber, ClaimStatus Status, decimal AllowedAmount,
    decimal DeductibleAmount, decimal CopayAmount, decimal CoinsuranceAmount, decimal MemberResponsibility,
    decimal PlanPaid, DateTime ReceivedAtUtc, IReadOnlyList<Reason> Reasons)
{
    public static ClaimDto From(Claim c, string memberNumber) => new(
        c.ClaimNumber, memberNumber, c.ProviderNpi, c.CptCode, c.ServiceDate, c.BilledAmount, c.PriorAuthNumber,
        c.Status, c.AllowedAmount, c.DeductibleAmount, c.CopayAmount, c.CoinsuranceAmount, c.MemberResponsibility,
        c.PlanPaid, c.ReceivedAtUtc, c.Adjustments.OrderBy(a => a.Id).Select(a => new Reason(a.Code, a.Description)).ToList());
}
