using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Provider> Providers => Set<Provider>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<StaffMember> StaffMembers => Set<StaffMember>();
    public DbSet<CatalogItem> CatalogItems => Set<CatalogItem>();
    public DbSet<CardPlanGroup> CardPlanGroups => Set<CardPlanGroup>();
    public DbSet<CardPlan> CardPlans => Set<CardPlan>();
    public DbSet<CardPlanEntitlement> CardPlanEntitlements => Set<CardPlanEntitlement>();
    public DbSet<UserCard> UserCards => Set<UserCard>();
    public DbSet<UserCardBalance> UserCardBalances => Set<UserCardBalance>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<RedemptionToken> RedemptionTokens => Set<RedemptionToken>();
    public DbSet<Redemption> Redemptions => Set<Redemption>();
    public DbSet<RedemptionLine> RedemptionLines => Set<RedemptionLine>();
    public DbSet<RedemptionLineAllocation> RedemptionLineAllocations => Set<RedemptionLineAllocation>();
    public DbSet<Settlement> Settlements => Set<Settlement>();
    public DbSet<SettlementLine> SettlementLines => Set<SettlementLine>();
    public DbSet<AdminAuditLog> AdminAuditLogs => Set<AdminAuditLog>();
    public DbSet<DashboardSection> DashboardSections => Set<DashboardSection>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<DeviceToken> DeviceTokens => Set<DeviceToken>();
    public DbSet<CardExpiryNotification> CardExpiryNotifications => Set<CardExpiryNotification>();

    // Add your feature DbSets here, e.g.:
    // public DbSet<Product> Products => Set<Product>();

    public bool IsSqlite => Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite";

    /// <summary>
    /// A collation for <c>EF.Functions.Collate</c> that sorts text like <see cref="StringComparer.Ordinal"/>.
    /// </summary>
    public string OrdinalCollation => IsSqlite ? "BINARY" : "Latin1_General_BIN2";

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        if (IsSqlite)
        {
            configurationBuilder.Properties<DateTimeOffset>()
                .HaveConversion<DateTimeOffsetToUtcTicksConverter>();
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<AppUser>()
            .Property(user => user.IsActive)
            .HasDefaultValue(true);
        modelBuilder.Entity<AppUser>()
            .Property(user => user.MustChangePassword)
            .HasDefaultValue(false);
        modelBuilder.Entity<AppUser>()
            .Property(user => user.CreatedAt)
            .IsRequired();
        modelBuilder.Entity<CairoDay>().HasNoKey().ToView(null);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
