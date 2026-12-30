using ClaimsEligibility.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace ClaimsEligibility.Api.Data;

/// <summary>
/// Loads synthetic demo data. All members are fictional; no real PHI.
/// Dates are relative to today so every scenario keeps working whenever the demo runs.
/// </summary>
public static class DemoSeeder
{
    public static async Task ResetAsync(AppDbContext db)
    {
        db.ClaimAdjustments.RemoveRange(db.ClaimAdjustments);
        db.Claims.RemoveRange(db.Claims);
        db.Members.RemoveRange(db.Members);
        db.Benefits.RemoveRange(db.Benefits);
        db.Plans.RemoveRange(db.Plans);
        db.FeeSchedule.RemoveRange(db.FeeSchedule);
        await db.SaveChangesAsync();
        await SeedAsync(db);
    }

    public static async Task SeedAsync(AppDbContext db)
    {
        if (await db.Members.AnyAsync()) return;

        var today = DateOnly.FromDateTime(DateTime.Today);
        var yearStart = new DateOnly(today.Year, 1, 1);

        db.FeeSchedule.AddRange(
            Fee("99203", "New patient office visit, low complexity", 165),
            Fee("99213", "Established patient office visit, low complexity", 110),
            Fee("99214", "Established patient office visit, moderate complexity", 160),
            Fee("99395", "Preventive check-up, age 18 to 39", 200),
            Fee("97110", "Physical therapy, therapeutic exercise (15 min)", 45),
            Fee("70551", "MRI of the brain without contrast", 520),
            Fee("80053", "Comprehensive metabolic blood panel", 18),
            Fee("90834", "Psychotherapy session, 45 minutes", 120),
            Fee("11950", "Cosmetic dermal filler injection", 350));

        var ppo = new Plan
        {
            Code = "PPO-GOLD", Name = "Gold PPO", AnnualDeductible = 1500, OutOfPocketMax = 6000,
            Benefits =
            {
                Copay("99203", 30), Copay("99213", 30), Copay("99214", 30), Copay("99395", 0),
                Coins("97110", 20, limit: 30), Coins("70551", 20, priorAuth: true), Coins("80053", 10),
                Copay("90834", 25), NotCovered("11950"),
            }
        };
        var hmo = new Plan
        {
            Code = "HMO-SILVER", Name = "Silver HMO", AnnualDeductible = 3000, OutOfPocketMax = 8000,
            Benefits =
            {
                Copay("99203", 40), Copay("99213", 40), Copay("99214", 40), Copay("99395", 0),
                Copay("97110", 40, limit: 12), Coins("70551", 30, priorAuth: true), Coins("80053", 20),
                Copay("90834", 40), NotCovered("11950"),
            }
        };
        db.Plans.AddRange(ppo, hmo);

        var members = new[]
        {
            Mem("MBR-100101", "Ava", "Thompson", new(1991, 4, 12), ppo, yearStart, null, CoverageStatus.Active),
            Mem("MBR-100102", "Marcus", "Lee", new(1985, 9, 3), ppo, yearStart.AddYears(-2), null, CoverageStatus.Active, 1500, 2100),
            Mem("MBR-100103", "Priya", "Nair", new(1996, 1, 27), hmo, yearStart.AddYears(-1), null, CoverageStatus.Active, 480, 960),
            Mem("MBR-100104", "Daniel", "Okafor", new(1979, 11, 8), hmo, yearStart.AddYears(-3), today.AddDays(-30), CoverageStatus.Terminated),
            Mem("MBR-100105", "Sofia", "Martinez", new(2001, 6, 15), ppo, today.AddDays(30), null, CoverageStatus.Active),
            Mem("MBR-100106", "Ethan", "Brooks", new(1988, 2, 20), hmo, yearStart.AddYears(-1), null, CoverageStatus.Suspended),
        };
        db.Members.AddRange(members);

        // Priya has used all 12 physical therapy visits on her HMO this year.
        var priya = members[2];
        for (var i = 0; i < 12; i++)
        {
            var date = yearStart.AddDays(i * 7);
            if (date > today) date = today;
            db.Claims.Add(new Claim
            {
                ClaimNumber = $"CLM-SEED{i + 1:D3}", Member = priya, ProviderNpi = "1234567893", CptCode = "97110",
                ServiceDate = date, BilledAmount = 60, Status = ClaimStatus.Approved, AllowedAmount = 45,
                CopayAmount = 40, MemberResponsibility = 40, PlanPaid = 5, ReceivedAtUtc = DateTime.UtcNow,
                Adjustments = { new() { Code = "45", Description = "Charge exceeds fee schedule/maximum allowable" },
                                new() { Code = "3", Description = "Co-payment amount" } }
            });
        }

        await db.SaveChangesAsync();
    }

    private static FeeScheduleItem Fee(string cpt, string desc, decimal allowed) =>
        new() { CptCode = cpt, Description = desc, AllowedAmount = allowed };

    private static Benefit Copay(string cpt, decimal copay, int? limit = null) =>
        new() { CptCode = cpt, IsCovered = true, Copay = copay, AnnualVisitLimit = limit };

    private static Benefit Coins(string cpt, decimal pct, bool priorAuth = false, int? limit = null) =>
        new() { CptCode = cpt, IsCovered = true, DeductibleApplies = true, CoinsurancePercent = pct, RequiresPriorAuth = priorAuth, AnnualVisitLimit = limit };

    private static Benefit NotCovered(string cpt) => new() { CptCode = cpt, IsCovered = false };

    private static Member Mem(string number, string first, string last, DateOnly dob, Plan plan, DateOnly start,
        DateOnly? end, CoverageStatus status, decimal deductibleMet = 0, decimal oopMet = 0) =>
        new()
        {
            MemberNumber = number, FirstName = first, LastName = last, DateOfBirth = dob, Plan = plan,
            CoverageStart = start, CoverageEnd = end, Status = status, DeductibleMet = deductibleMet, OutOfPocketMet = oopMet
        };
}
