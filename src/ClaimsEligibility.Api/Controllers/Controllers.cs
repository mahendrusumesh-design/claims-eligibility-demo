using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ClaimsEligibility.Api.Contracts;
using ClaimsEligibility.Api.Data;
using ClaimsEligibility.Api.Services;
using ClaimsEligibility.Core.Domain;
using ClaimsEligibility.Core.Rules;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace ClaimsEligibility.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(IConfiguration config, TimeProvider clock) : ControllerBase
{
    /// <summary>Issues a JWT for the demo user. A real system would use an identity provider (Entra ID, Auth0, Cognito).</summary>
    [HttpPost("token")]
    [AllowAnonymous]
    public ActionResult<TokenResponse> Token(TokenRequest req)
    {
        if (!FixedEquals(req.Username, config["Demo:Username"]) || !FixedEquals(req.Password, config["Demo:Password"]))
            return Unauthorized(new ProblemDetails { Title = "Invalid username or password" });

        var expires = clock.GetUtcNow().UtcDateTime.AddHours(2);
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"]!));
        var token = new JwtSecurityToken(
            issuer: config["Jwt:Issuer"],
            audience: config["Jwt:Audience"],
            claims: new[] { new System.Security.Claims.Claim(ClaimTypes.Name, req.Username), new System.Security.Claims.Claim(ClaimTypes.Role, "ClaimsProcessor") },
            expires: expires,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

        return new TokenResponse(new JwtSecurityTokenHandler().WriteToken(token), expires);
    }

    private static bool FixedEquals(string a, string? b) =>
        b is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}

[ApiController]
[Route("api/members")]
public class MembersController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<MemberDto>> List([FromQuery] string? search, CancellationToken ct)
    {
        var q = db.Members.AsNoTracking().Include(m => m.Plan).AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(m => m.MemberNumber.Contains(search) || m.LastName.Contains(search) || m.FirstName.Contains(search));
        var members = await q.OrderBy(m => m.MemberNumber).Take(50).ToListAsync(ct);
        return members.Select(MemberDto.From).ToList();
    }

    [HttpGet("{memberNumber}")]
    public async Task<ActionResult<MemberDto>> Get(string memberNumber, CancellationToken ct)
    {
        var m = await db.Members.AsNoTracking().Include(x => x.Plan).FirstOrDefaultAsync(x => x.MemberNumber == memberNumber, ct);
        return m is null ? NotFound() : MemberDto.From(m);
    }
}

[ApiController]
[Route("api/eligibility")]
public class EligibilityController(ClaimsService claims) : ControllerBase
{
    /// <summary>Checks coverage and benefits for a member on a date, with a cost estimate when a CPT code is given.</summary>
    [HttpGet]
    public async Task<ActionResult<EligibilityResponse>> Check(
        [FromQuery] string memberNumber, [FromQuery] DateOnly serviceDate, [FromQuery] string? cptCode, CancellationToken ct)
    {
        var result = await claims.CheckEligibilityAsync(memberNumber, serviceDate, cptCode, ct);
        return result is null ? NotFound(new ProblemDetails { Title = $"Member {memberNumber} not found" }) : result;
    }
}

[ApiController]
[Route("api/claims")]
public class ClaimsController(ClaimsService claims, TimeProvider clock) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<ClaimDto>> List([FromQuery] string? memberNumber, [FromQuery] ClaimStatus? status, CancellationToken ct) =>
        claims.ListAsync(memberNumber, status, ct);

    [HttpGet("{claimNumber}")]
    public async Task<ActionResult<ClaimDto>> Get(string claimNumber, CancellationToken ct)
    {
        var c = await claims.GetAsync(claimNumber, ct);
        return c is null ? NotFound() : c;
    }

    /// <summary>Submits a professional claim line and adjudicates it immediately.</summary>
    [HttpPost]
    public async Task<ActionResult<ClaimDto>> Submit(SubmitClaimRequest req, CancellationToken ct)
    {
        if (!NpiValidator.IsValid(req.ProviderNpi))
            ModelState.AddModelError(nameof(req.ProviderNpi), "NPI check digit is invalid.");
        if (req.ServiceDate > DateOnly.FromDateTime(clock.GetLocalNow().DateTime))
            ModelState.AddModelError(nameof(req.ServiceDate), "Service date cannot be in the future.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var claim = await claims.SubmitAsync(req, ct);
        if (claim is null) return NotFound(new ProblemDetails { Title = $"Member {req.MemberNumber} not found" });
        return CreatedAtAction(nameof(Get), new { claimNumber = claim.ClaimNumber }, claim);
    }
}

[ApiController]
[Route("api/reference")]
public class ReferenceController(AppDbContext db) : ControllerBase
{
    [HttpGet("procedures")]
    public async Task<IReadOnlyList<ProcedureDto>> Procedures(CancellationToken ct) =>
        await db.FeeSchedule.AsNoTracking().OrderBy(f => f.CptCode)
            .Select(f => new ProcedureDto(f.CptCode, f.Description, f.AllowedAmount)).ToListAsync(ct);
}

[ApiController]
[Route("api/admin")]
[Authorize(Roles = "ClaimsProcessor")]
public class AdminController(AppDbContext db) : ControllerBase
{
    /// <summary>Restores the synthetic demo data.</summary>
    [HttpPost("reset-demo")]
    public async Task<IActionResult> Reset()
    {
        await DemoSeeder.ResetAsync(db);
        return NoContent();
    }
}
