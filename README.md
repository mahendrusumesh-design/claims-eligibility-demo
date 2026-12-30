# Claims Eligibility & Adjudication Demo

A small, working version of the core of a US health insurance claims system: **real-time eligibility checks** and **automatic claim adjudication** with deductible, copay, coinsurance and out-of-pocket rules.

Built with **ASP.NET Core 8, Entity Framework Core, SQL Server, React and TypeScript**.

![Claims eligibility console](docs/screenshot.jpg)

> All members, plans and prices are synthetic. No real patient data (PHI) is used anywhere.

---

## What it does

- **Eligibility & benefits check** (like an X12 270/271): is the member covered on this date, is the procedure covered, is prior authorization needed, how many visits are left, and what will the member pay?
- **Claim adjudication**: submit a claim line and get an instant decision (Approved, Denied or Pended), with standard **CARC reason codes** and a full cost breakdown.
- **Accumulators**: approved claims update the member's deductible and out-of-pocket totals, protected by SQL Server `rowversion` optimistic concurrency.
- **JWT-secured REST API** with Swagger, validation and ProblemDetails errors.
- **React console** to look up members, run checks, submit claims and review claim history.

## Adjudication rules

Rules run in this order; the first failure decides the claim.

| # | Rule | Result | Code |
|---|------|--------|------|
| 1 | Procedure code exists in the fee schedule | Denied | CARC 181 |
| 2 | Service date is on or after coverage start | Denied | CARC 26 |
| 3 | Service date is on or before coverage end | Denied | CARC 27 |
| 4 | Coverage is not suspended | Pended | PEND-COV |
| 5 | Not a duplicate (same member, provider, procedure, date) | Denied | CARC 18 |
| 6 | Procedure is a covered benefit on the member's plan | Denied | CARC 204 |
| 7 | Prior authorization number given when required | Denied | CARC 197 |
| 8 | Annual visit limit not reached | Denied | CARC 119 |
| 9 | Billed amount under $10,000 | Pended | PEND-HIGH |
| 10 | Price the claim | Approved | CARC 45, 1, 3, 2 |

**Pricing** (`AdjudicationEngine.Price`):

1. Allowed amount = lower of billed amount and fee schedule amount (CARC 45 when billed is higher).
2. Deductible applies first, if the benefit uses it (CARC 1).
3. Then the fixed copay (CARC 3).
4. Then coinsurance as a percentage of what is left, rounded to cents (CARC 2).
5. The member's total is capped at their remaining out-of-pocket maximum; the plan pays the rest.

Provider NPIs are validated with the CMS Luhn check digit (`80840` prefix).

## Architecture

```
web/                         React + TypeScript (Vite)
src/ClaimsEligibility.Core   Domain entities + rules engine (pure C#, no dependencies)
src/ClaimsEligibility.Api    ASP.NET Core Web API, EF Core, SQL Server, JWT, Swagger
tests/ClaimsEligibility.Tests  xUnit tests for the rules engine and NPI validation
```

Design choices:

- **The rules engine is pure.** `AdjudicationEngine` takes everything it needs as input and returns a decision. It has no database or framework code, so every rule is unit-tested in milliseconds.
- **The service layer loads data and saves results.** `ClaimsService` gathers the member, plan, fee, duplicate check and visit count, calls the engine, stores the claim and updates accumulators in one transaction.
- **Concurrency-safe accumulators.** Two claims for the same member at once can't both spend the same deductible: `rowversion` detects the conflict and the claim is adjudicated again.
- **PHI-safe logging.** Logs contain claim and member numbers and outcomes only, never names or dates of birth.
- **Indexed for the hot queries.** `(MemberId, CptCode, ServiceDate)` covers both the duplicate check and the yearly visit count.
- **Seed data uses dates relative to today**, so every scenario keeps working whenever you run it. "Reset demo data" reloads it.

## Run it locally

**Requirements:** .NET 8 SDK, Node.js 20+, and SQL Server (LocalDB comes with Visual Studio; or use Docker below).

```bash
# 1. API: creates the database, applies migrations and seeds demo data on first run
dotnet run --project src/ClaimsEligibility.Api --launch-profile http
# Swagger UI: http://localhost:5076/swagger

# 2. Frontend (in a second terminal)
cd web
npm install
npm run dev
# Open http://localhost:5173  (demo login: demo / demo123)
```

**No LocalDB?** Start SQL Server in Docker and point the API at it:

```bash
docker compose up -d
ConnectionStrings__Default="Server=localhost,1433;Database=ClaimsEligibilityDemo;User Id=sa;Password=Demo_Passw0rd!;TrustServerCertificate=True" \
  dotnet run --project src/ClaimsEligibility.Api --launch-profile http
```

**Tests:**

```bash
dotnet test
```

## Try these scenarios

| Member | Procedure | Expected |
|--------|-----------|----------|
| Ava Thompson (MBR-100101) | 99213 office visit | Approved, $30 copay |
| Ava Thompson | 70551 MRI, no prior auth | Denied 197 |
| Ava Thompson | 70551 MRI with auth `PA-1` | Approved, all deductible |
| Marcus Lee (MBR-100102) | 70551 MRI with auth | Approved, 20% coinsurance |
| Priya Nair (MBR-100103) | 97110 physical therapy | Denied 119, 12 of 12 visits used |
| Daniel Okafor (MBR-100104) | any | Denied 27, coverage ended |
| Sofia Martinez (MBR-100105) | any | Denied 26, coverage not started |
| Ethan Brooks (MBR-100106) | any | Pended, coverage suspended |
| Any member | 11950 cosmetic filler | Denied 204 |
| Any | Same claim twice | Denied 18 |

## API

All endpoints except `POST /api/auth/token` and `GET /health` need a bearer token.

| Method | Path | Purpose |
|--------|------|---------|
| POST | `/api/auth/token` | Get a JWT (demo user) |
| GET | `/api/members?search=` | Find members |
| GET | `/api/members/{memberNumber}` | Member, plan and accumulators |
| GET | `/api/eligibility?memberNumber=&serviceDate=&cptCode=` | Eligibility, benefits and cost estimate |
| POST | `/api/claims` | Submit and adjudicate a claim |
| GET | `/api/claims?memberNumber=&status=` | Claim history |
| GET | `/api/claims/{claimNumber}` | One claim with reason codes |
| GET | `/api/reference/procedures` | Fee schedule |
| POST | `/api/admin/reset-demo` | Restore demo data |

Example:

```bash
TOKEN=$(curl -s -X POST localhost:5076/api/auth/token -H "Content-Type: application/json" \
  -d '{"username":"demo","password":"demo123"}' | jq -r .accessToken)

curl -s -X POST localhost:5076/api/claims -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"memberNumber":"MBR-100101","providerNpi":"1234567893","cptCode":"99213","serviceDate":"2026-12-30","billedAmount":150}'
```

## Not included (on purpose)

This is a focused demo. A production system would add: X12 837/835 EDI parsing, multi-line claims, plan-year accumulators separate from the member record, an identity provider instead of the demo login, audit tables, and encryption of PHI at rest.

## Notes

- The demo JWT key and login in `appsettings.Development.json` are for local use only. Set `Jwt__Key` through user-secrets or environment variables anywhere else.
- Fee schedule amounts are made up. Procedure descriptions are short plain-English summaries; CPT® is a registered trademark of the American Medical Association.

---

Built by **Sumesh Mahendru**, .NET + React developer for healthcare and SaaS teams. [LinkedIn](https://www.linkedin.com/in/sumesh-mahendru-60564b238)
