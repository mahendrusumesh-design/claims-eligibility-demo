using ClaimsEligibility.Api.Contracts;
using ClaimsEligibility.Api.Data;
using ClaimsEligibility.Core.Domain;
using ClaimsEligibility.Core.Rules;
using Microsoft.EntityFrameworkCore;

namespace ClaimsEligibility.Api.Services;

public class ClaimsService(AppDbContext db, ILogger<ClaimsService> log, TimeProvider clock)
{
    private const int MaxConcurrencyRetries = 3;

    public async Task<EligibilityResponse?> CheckEligibilityAsync(string memberNumber, DateOnly serviceDate, string? cptCode, CancellationToken ct)
    {
        var member = await LoadMemberAsync(memberNumber, ct);
        if (member is null) return null;

        FeeScheduleItem? fee = null;
        var visitsUsed = 0;
        if (!string.IsNullOrWhiteSpace(cptCode))
        {
            fee = await db.FeeSchedule.AsNoTracking().FirstOrDefaultAsync(f => f.CptCode == cptCode, ct);
            visitsUsed = await CountVisitsAsync(member.Id, cptCode, serviceDate, ct);
        }

        var r = AdjudicationEngine.CheckEligibility(member, member.Plan!, serviceDate, cptCode, fee, visitsUsed);
        return new EligibilityResponse(
            MemberDto.From(member), serviceDate, fee is null ? null : new ProcedureDto(fee.CptCode, fee.Description, fee.AllowedAmount),
            r.IsEligible, r.CoverageActive, r.IsCovered, r.RequiresPriorAuth, r.VisitsRemaining,
            r.DeductibleRemaining, r.OutOfPocketRemaining, r.Estimate, r.Issues);
    }

    public async Task<ClaimDto?> SubmitAsync(SubmitClaimRequest req, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var member = await db.Members.Include(m => m.Plan).ThenInclude(p => p!.Benefits)
                .FirstOrDefaultAsync(m => m.MemberNumber == req.MemberNumber, ct);
            if (member is null) return null;

            var fee = await db.FeeSchedule.AsNoTracking().FirstOrDefaultAsync(f => f.CptCode == req.CptCode, ct);
            var isDuplicate = await db.Claims.AnyAsync(c =>
                c.MemberId == member.Id && c.CptCode == req.CptCode && c.ServiceDate == req.ServiceDate &&
                c.ProviderNpi == req.ProviderNpi && c.Status != ClaimStatus.Denied, ct);
            var visitsUsed = await CountVisitsAsync(member.Id, req.CptCode, req.ServiceDate, ct);

            var result = AdjudicationEngine.Adjudicate(new AdjudicationInput(
                member, member.Plan!, fee, req.CptCode, req.ServiceDate, req.BilledAmount,
                req.PriorAuthNumber, visitsUsed, isDuplicate));

            var cost = result.CostShare;
            var claim = new Claim
            {
                ClaimNumber = NewClaimNumber(),
                MemberId = member.Id,
                ProviderNpi = req.ProviderNpi,
                CptCode = req.CptCode,
                ServiceDate = req.ServiceDate,
                BilledAmount = req.BilledAmount,
                PriorAuthNumber = string.IsNullOrWhiteSpace(req.PriorAuthNumber) ? null : req.PriorAuthNumber.Trim(),
                Status = result.Status,
                AllowedAmount = cost.Allowed,
                DeductibleAmount = cost.Deductible,
                CopayAmount = cost.Copay,
                CoinsuranceAmount = cost.Coinsurance,
                MemberResponsibility = cost.MemberPays,
                PlanPaid = cost.PlanPays,
                ReceivedAtUtc = clock.GetUtcNow().UtcDateTime,
                Adjustments = result.Reasons.Select(r => new ClaimAdjustment { Code = r.Code, Description = r.Description }).ToList()
            };
            db.Claims.Add(claim);

            if (result.Status == ClaimStatus.Approved)
            {
                member.DeductibleMet += cost.Deductible;
                member.OutOfPocketMet += cost.MemberPays;
            }

            try
            {
                await db.SaveChangesAsync(ct);
                // Log identifiers and outcome only: never names, dates of birth or other PHI.
                log.LogInformation("Claim {ClaimNumber} for {MemberNumber} adjudicated {Status} ({Reasons})",
                    claim.ClaimNumber, member.MemberNumber, claim.Status, string.Join(",", result.Reasons.Select(r => r.Code)));
                return ClaimDto.From(claim, member.MemberNumber);
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxConcurrencyRetries)
            {
                // Another claim changed this member's accumulators first: reload and adjudicate again.
                log.LogWarning("Accumulator conflict for {MemberNumber}, retrying (attempt {Attempt})", member.MemberNumber, attempt);
                db.ChangeTracker.Clear();
            }
        }
    }

    public async Task<IReadOnlyList<ClaimDto>> ListAsync(string? memberNumber, ClaimStatus? status, CancellationToken ct)
    {
        var q = db.Claims.AsNoTracking().Include(c => c.Adjustments).Include(c => c.Member).AsQueryable();
        if (!string.IsNullOrWhiteSpace(memberNumber)) q = q.Where(c => c.Member!.MemberNumber == memberNumber);
        if (status is not null) q = q.Where(c => c.Status == status);

        var claims = await q.OrderByDescending(c => c.Id).Take(200).ToListAsync(ct);
        return claims.Select(c => ClaimDto.From(c, c.Member!.MemberNumber)).ToList();
    }

    public async Task<ClaimDto?> GetAsync(string claimNumber, CancellationToken ct)
    {
        var c = await db.Claims.AsNoTracking().Include(x => x.Adjustments).Include(x => x.Member)
            .FirstOrDefaultAsync(x => x.ClaimNumber == claimNumber, ct);
        return c is null ? null : ClaimDto.From(c, c.Member!.MemberNumber);
    }

    private Task<Member?> LoadMemberAsync(string memberNumber, CancellationToken ct) =>
        db.Members.AsNoTracking().Include(m => m.Plan).ThenInclude(p => p!.Benefits)
            .FirstOrDefaultAsync(m => m.MemberNumber == memberNumber, ct);

    private Task<int> CountVisitsAsync(int memberId, string cptCode, DateOnly serviceDate, CancellationToken ct)
    {
        var from = new DateOnly(serviceDate.Year, 1, 1);
        var to = from.AddYears(1);
        return db.Claims.CountAsync(c => c.MemberId == memberId && c.CptCode == cptCode &&
            c.Status == ClaimStatus.Approved && c.ServiceDate >= from && c.ServiceDate < to, ct);
    }

    private static string NewClaimNumber() => $"CLM-{Guid.NewGuid():N}"[..12].ToUpperInvariant();
}
