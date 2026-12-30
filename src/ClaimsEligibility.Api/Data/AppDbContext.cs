using ClaimsEligibility.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace ClaimsEligibility.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<Benefit> Benefits => Set<Benefit>();
    public DbSet<FeeScheduleItem> FeeSchedule => Set<FeeScheduleItem>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<Claim> Claims => Set<Claim>();
    public DbSet<ClaimAdjustment> ClaimAdjustments => Set<ClaimAdjustment>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<decimal>().HavePrecision(12, 2);
        builder.Properties<string>().HaveMaxLength(100);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Plan>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(20);
            e.HasMany(x => x.Benefits).WithOne().HasForeignKey(x => x.PlanId);
        });

        b.Entity<Benefit>(e =>
        {
            e.Property(x => x.CptCode).HasMaxLength(5);
            e.Property(x => x.CoinsurancePercent).HasPrecision(5, 2);
            e.HasIndex(x => new { x.PlanId, x.CptCode }).IsUnique();
        });

        b.Entity<FeeScheduleItem>(e =>
        {
            e.HasKey(x => x.CptCode);
            e.Property(x => x.CptCode).HasMaxLength(5);
            e.Property(x => x.Description).HasMaxLength(200);
        });

        b.Entity<Member>(e =>
        {
            e.HasIndex(x => x.MemberNumber).IsUnique();
            e.Property(x => x.MemberNumber).HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId);
        });

        b.Entity<Claim>(e =>
        {
            e.HasIndex(x => x.ClaimNumber).IsUnique();
            e.Property(x => x.ClaimNumber).HasMaxLength(20);
            e.Property(x => x.ProviderNpi).HasMaxLength(10);
            e.Property(x => x.CptCode).HasMaxLength(5);
            e.Property(x => x.PriorAuthNumber).HasMaxLength(30);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            // Covers the duplicate check and the yearly visit count.
            e.HasIndex(x => new { x.MemberId, x.CptCode, x.ServiceDate });
            e.HasOne(x => x.Member).WithMany().HasForeignKey(x => x.MemberId);
            e.HasMany(x => x.Adjustments).WithOne().HasForeignKey(x => x.ClaimId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ClaimAdjustment>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(10);
            e.Property(x => x.Description).HasMaxLength(200);
        });
    }
}
