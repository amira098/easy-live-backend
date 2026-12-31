using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.IntegrationTests;

internal sealed record LargeDataSize(
    int LedgerEntries,
    int Redemptions,
    int OtherCards,
    int OtherSettlements,
    int AuditLogs,
    int Notifications);

internal sealed record LargeDataUsers(Guid Admin, Guid Customer, Guid OtherCustomer, Guid Owner, Guid OtherOwner);

/// <summary>
/// A repeatable data set for one busy customer and one busy provider, with other customers and a second provider as
/// noise. It is kept in memory as well, so that a test can compute the expected answer without the database. Many
/// rows share a timestamp on purpose, to exercise the tiebreakers.
/// </summary>
internal sealed class LargeDataSet
{
    private const int HistoryDays = 360;

    private readonly Random _random = new(20261231);
    private readonly DateTimeOffset _now;

    public LargeDataSet(LargeDataSize size, LargeDataUsers users, DateTimeOffset now)
    {
        _now = now;
        Category[] categories =
        [
            new() { Name = "Large groceries", NameAr = "بقالة", CreatedAt = now },
            new() { Name = "large laundry", NameAr = "غسيل", CreatedAt = now }
        ];
        Categories.AddRange(categories);
        Provider = AddProvider("Large provider", categories[0], users.Owner);
        OtherProvider = AddProvider("another provider", categories[1], users.OtherOwner);
        Branch[] branches =
            [AddBranch(Provider, "North"), AddBranch(Provider, "South"), AddBranch(Provider, "South")];
        Branch otherBranch = AddBranch(OtherProvider, "Main");
        CatalogItem[] items = Enumerable.Range(0, 12).Select(index => AddItem(Provider, $"Item {index}")).ToArray();
        CatalogItem[] otherItems = [AddItem(OtherProvider, "Wash")];

        AddCards(size, users, categories);
        AddLedger(size.LedgerEntries, users.Customer);
        AddLedger(size.LedgerEntries / 5, users.OtherCustomer);
        AddRedemptions(size.Redemptions, users.Customer, branches, items);
        AddRedemptions(size.Redemptions / 4, users.OtherCustomer, [otherBranch], otherItems);
        AddSettlements(size.OtherSettlements);
        AddAuditLogs(size.AuditLogs, users.Admin);
        AddNotifications(size.Notifications, users.Customer);
    }

    public Provider Provider { get; }
    public Provider OtherProvider { get; }
    public List<Category> Categories { get; } = [];
    public List<Provider> Providers { get; } = [];
    public List<Branch> Branches { get; } = [];
    public List<CatalogItem> Items { get; } = [];
    public List<UserCard> Cards { get; } = [];
    public List<UserCardBalance> Balances { get; } = [];
    public List<LedgerEntry> Ledger { get; } = [];
    public List<Redemption> Redemptions { get; } = [];
    public List<Settlement> Settlements { get; } = [];
    public List<AdminAuditLog> AuditLogs { get; } = [];
    public List<Notification> Notifications { get; } = [];

    public async Task InsertAsync(AppDbContext db, string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await BulkInsertAsync(db, connection, Categories);
        await BulkInsertAsync(db, connection, Providers);
        await BulkInsertAsync(db, connection, Branches);
        await BulkInsertAsync(db, connection, Items);
        await BulkInsertAsync(db, connection, Cards);
        await BulkInsertAsync(db, connection, Balances);
        await BulkInsertAsync(db, connection, Ledger);
        await BulkInsertAsync(db, connection, Redemptions);
        List<RedemptionLine> lines = Redemptions.SelectMany(redemption => redemption.Lines).ToList();
        await BulkInsertAsync(db, connection, lines);
        await BulkInsertAsync(db, connection, lines.SelectMany(line => line.Allocations).ToList());
        await BulkInsertAsync(db, connection, Settlements);
        await BulkInsertAsync(db, connection, Settlements.SelectMany(settlement => settlement.Lines).ToList());
        await BulkInsertAsync(db, connection, AuditLogs);
        await BulkInsertAsync(db, connection, Notifications);
    }

    /// <summary>
    /// Copies the rows into an unindexed temporary table first. A bulk copy straight into an indexed table asks for a
    /// fixed 32 MB sort grant, even for three rows, and waits forever on a small or busy SQL Server Express.
    /// </summary>
    private static async Task BulkInsertAsync<T>(AppDbContext db, SqlConnection connection, List<T> rows)
        where T : class
    {
        IEntityType entityType = db.Model.FindEntityType(typeof(T))!;
        IProperty[] properties = entityType.GetProperties().ToArray();
        string tableName = entityType.GetTableName()!;
        string columns = string.Join(", ", properties.Select(property => $"[{property.GetColumnName()}]"));
        await ExecuteAsync(connection, $"SELECT TOP 0 {columns} INTO [#{tableName}] FROM [{tableName}];");
        using var table = new DataTable();
        using var bulkCopy = new SqlBulkCopy(connection)
        {
            DestinationTableName = $"[#{tableName}]",
            BulkCopyTimeout = 120
        };
        foreach (IProperty property in properties)
        {
            Type type = property.GetTypeMapping().Converter?.ProviderClrType ?? property.ClrType;
            string column = property.GetColumnName();
            table.Columns.Add(column, Nullable.GetUnderlyingType(type) ?? type);
            bulkCopy.ColumnMappings.Add(column, column);
        }

        foreach (T[] chunk in rows.Chunk(5_000))
        {
            foreach (T row in chunk)
            {
                table.Rows.Add(properties.Select(property => ToColumnValue(property, row)).ToArray());
            }

            await bulkCopy.WriteToServerAsync(table);
            await ExecuteAsync(
                connection,
                $"INSERT INTO [{tableName}] ({columns}) SELECT {columns} FROM [#{tableName}] " +
                $"OPTION (MAX_GRANT_PERCENT = 10); TRUNCATE TABLE [#{tableName}];");
            table.Clear();
        }

        await ExecuteAsync(connection, $"DROP TABLE [#{tableName}];");
    }

    private static object ToColumnValue(IProperty property, object row)
    {
        object? value = property.PropertyInfo!.GetValue(row);
        return (property.GetTypeMapping().Converter is { } converter ? converter.ConvertToProvider(value) : value)
            ?? DBNull.Value;
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using SqlCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }

    private DateTimeOffset RandomInstant(int maximumDaysAgo)
    {
        // Whole minutes, so that many rows of a large set share a timestamp.
        DateTimeOffset instant = _now.AddMinutes(-_random.Next(1, maximumDaysAgo * 24 * 60));
        return new DateTimeOffset(instant.Ticks - instant.Ticks % TimeSpan.TicksPerMinute, TimeSpan.Zero);
    }

    private Provider AddProvider(string name, Category category, Guid ownerId)
    {
        var provider = new Provider
        {
            Name = name,
            CategoryId = category.Id,
            Category = category,
            OwnerUserId = ownerId,
            CreatedAt = _now
        };
        Providers.Add(provider);
        return provider;
    }

    private Branch AddBranch(Provider provider, string name)
    {
        var branch = new Branch { ProviderId = provider.Id, Name = name, Address = "Address", CreatedAt = _now };
        Branches.Add(branch);
        return branch;
    }

    private CatalogItem AddItem(Provider provider, string name)
    {
        var item = new CatalogItem
        {
            ProviderId = provider.Id,
            Name = name,
            Price = _random.Next(100, 5000) / 100m,
            CreatedAt = _now
        };
        Items.Add(item);
        return item;
    }

    private void AddCards(LargeDataSize size, LargeDataUsers users, Category[] categories)
    {
        (Guid Id, string Name)[] plans =
        [
            (Guid.CreateVersion7(), "Gold plan"),
            (Guid.CreateVersion7(), "gold basic"),
            (Guid.CreateVersion7(), "Silver plan")
        ];
        var groupId = Guid.CreateVersion7();
        UserCardStatus[] customerStatuses =
            [UserCardStatus.Active, UserCardStatus.Active, UserCardStatus.Expired, UserCardStatus.Cancelled];
        for (int index = 0; index < customerStatuses.Length + size.OtherCards; index++)
        {
            bool isCustomerCard = index < customerStatuses.Length;
            UserCardStatus status = isCustomerCard ? customerStatuses[index] : (UserCardStatus)(index % 4);
            (Guid planId, string planName) = plans[_random.Next(plans.Length)];
            DateTimeOffset purchasedAt = RandomInstant(HistoryDays);
            bool isActivated = status is not UserCardStatus.PendingPayment;
            var card = new UserCard
            {
                UserId = isCustomerCard ? users.Customer : users.OtherCustomer,
                CardPlanId = planId,
                PlanName = planName,
                CardPlanGroupId = groupId,
                GroupName = "Large group",
                GroupType = CardPlanGroupType.Group,
                CategoryId = index % 3 == 0 ? categories[index % 2].Id : null,
                Status = status,
                PricePaid = _random.Next(100, 100_000) / 100m,
                PurchasedAt = purchasedAt,
                ActivatedAt = isActivated ? purchasedAt : null,
                ExpiresAt = !isActivated || index % 5 == 0
                    ? null
                    : status == UserCardStatus.Active
                        ? _now.AddMinutes(_random.Next(-1000, 90 * 24 * 60))
                        : purchasedAt.AddDays(30),
                CreatedAt = purchasedAt
            };
            Cards.Add(card);
            foreach (CardPlanEntitlementKind kind in isActivated
                ? isCustomerCard
                    ? Enum.GetValues<CardPlanEntitlementKind>()
                    : [(CardPlanEntitlementKind)(index % 3)]
                : [])
            {
                var balance = new UserCardBalance
                {
                    UserCardId = card.Id,
                    UserCard = card,
                    Kind = kind,
                    CategoryId = card.CategoryId,
                    ServiceCode = kind == CardPlanEntitlementKind.ServiceUnits ? "WASH" : null,
                    InitialAmount = 1000m,
                    RemainingAmount = index % 7 == 0 ? 0m : _random.Next(1, 1000),
                    CreatedAt = purchasedAt
                };
                card.Balances.Add(balance);
                Balances.Add(balance);
            }
        }
    }

    private void AddLedger(int count, Guid userId)
    {
        UserCardBalance[] balances = Balances.Where(balance => balance.UserCard.UserId == userId).ToArray();
        for (int index = 0; index < count; index++)
        {
            UserCardBalance balance = balances[index % balances.Length];
            Ledger.Add(new LedgerEntry
            {
                UserCardBalanceId = balance.Id,
                UserCardBalance = balance,
                Type = (LedgerEntryType)(index % 4),
                Amount = _random.Next(-1000, 1000) / 10m,
                BalanceAfter = 100m,
                ReferenceType = "LargeData",
                ReferenceId = balance.Id,
                CreatedAt = RandomInstant(HistoryDays)
            });
        }
    }

    private void AddRedemptions(int count, Guid customerId, Branch[] branches, CatalogItem[] items)
    {
        Guid[] cashiers = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        UserCardBalance[] balances = Balances
            .Where(balance => balance.UserCard.UserId == customerId)
            .Take(12)
            .ToArray();
        for (int index = 0; index < count; index++)
        {
            DateTimeOffset createdAt = RandomInstant(HistoryDays);
            Branch branch = branches[_random.Next(branches.Length)];
            bool isReversed = index % 10 == 0;
            var redemption = new Redemption
            {
                UserId = customerId,
                ProviderId = branch.ProviderId,
                BranchId = branch.Id,
                Branch = branch,
                Provider = Providers.Single(provider => provider.Id == branch.ProviderId),
                CashierUserId = cashiers[_random.Next(cashiers.Length)],
                IdempotencyKey = $"large-{index}",
                Status = isReversed ? RedemptionStatus.Reversed : RedemptionStatus.Completed,
                ReversedAt = isReversed ? _now.AddMinutes(-1) : null,
                ReversalReason = isReversed ? "Large data reversal" : null,
                CreatedAt = createdAt
            };
            for (int lineIndex = 0; lineIndex <= index % 2; lineIndex++)
            {
                CatalogItem item = items[_random.Next(items.Length)];
                int quantity = _random.Next(1, 4);
                var line = new RedemptionLine
                {
                    RedemptionId = redemption.Id,
                    CatalogItemId = item.Id,
                    // Renamed 15 days ago: the dashboard must show the latest name.
                    ItemNameSnapshot = createdAt < _now.AddDays(-15) ? $"Old {item.Name}" : item.Name,
                    Quantity = quantity,
                    UnitPriceSnapshot = item.Price,
                    LineTotal = item.Price * quantity,
                    CreatedAt = createdAt
                };
                UserCardBalance balance = balances[_random.Next(balances.Length)];
                line.Allocations.Add(new RedemptionLineAllocation
                {
                    RedemptionLineId = line.Id,
                    UserCardBalanceId = balance.Id,
                    UserCardBalance = balance,
                    AmountOrUnitsDeducted = line.LineTotal,
                    CreatedAt = createdAt
                });
                redemption.Lines.Add(line);
            }

            redemption.TotalAmount = redemption.Lines.Sum(line => line.LineTotal);
            Redemptions.Add(redemption);
        }
    }

    /// <summary>
    /// The busy provider gets three real settlements, for days 360 to 270 ago. The other provider gets empty ones,
    /// some of them deleted.
    /// </summary>
    private void AddSettlements(int otherCount)
    {
        DateOnly today = CairoPeriodResolver.CairoDate(_now);
        for (int index = 0; index < 3; index++)
        {
            DateOnly start = today.AddDays(-HistoryDays + index * 30);
            Settlement settlement = AddSettlement(
                Provider,
                start,
                start.AddDays(29),
                index == 2 ? SettlementStatus.Approved : SettlementStatus.Paid);
            foreach (Redemption redemption in Redemptions.Where(redemption =>
                redemption.ProviderId == Provider.Id &&
                redemption.CreatedAt >= settlement.PeriodStartUtc &&
                redemption.CreatedAt < settlement.PeriodEndUtc))
            {
                // Most reversals happened after settling; every fourth was already adjusted here.
                bool isAdjusted = redemption.Status == RedemptionStatus.Reversed && settlement.Lines.Count % 4 == 0;
                AddLine(settlement, SettlementLineKind.Redemption, redemption);
                if (isAdjusted)
                {
                    AddLine(settlement, SettlementLineKind.ReversalAdjustment, redemption);
                }
            }

            settlement.TotalAmount = settlement.Lines.Sum(line => line.Amount);
        }

        for (int index = 0; index < otherCount; index++)
        {
            DateOnly start = today.AddDays(-_random.Next(1, 700));
            Settlement settlement = AddSettlement(OtherProvider, start, start, (SettlementStatus)(index % 3));
            settlement.TotalAmount = _random.Next(-1000, 100_000) / 100m;
            settlement.IsDeleted = index % 11 == 0;
        }
    }

    private Settlement AddSettlement(Provider provider, DateOnly start, DateOnly end, SettlementStatus status)
    {
        UtcPeriod period = CairoPeriodResolver.ResolveInclusiveDates(start, end);
        var settlement = new Settlement
        {
            ProviderId = provider.Id,
            Provider = provider,
            PeriodStart = start,
            PeriodEnd = end,
            PeriodStartUtc = period.Start,
            PeriodEndUtc = period.End,
            Status = status,
            CreatedAt = RandomInstant(HistoryDays)
        };
        Settlements.Add(settlement);
        return settlement;
    }

    private static void AddLine(Settlement settlement, SettlementLineKind kind, Redemption redemption)
        => settlement.Lines.Add(new SettlementLine
        {
            SettlementId = settlement.Id,
            Settlement = settlement,
            Kind = kind,
            RedemptionId = redemption.Id,
            Redemption = redemption,
            Amount = kind == SettlementLineKind.Redemption ? redemption.TotalAmount : -redemption.TotalAmount,
            CreatedAt = settlement.CreatedAt
        });

    private void AddAuditLogs(int count, Guid adminId)
        => AuditLogs.AddRange(Enumerable.Range(0, count).Select(index => new AdminAuditLog
        {
            AdminUserId = adminId,
            Action = index % 3 == 0 ? "LargeA" : "LargeB",
            EntityType = "LargeData",
            EntityId = Guid.Empty,
            DetailsJson = $"{{\"index\":{index},\"text\":\"{new string('x', 500)}\"}}",
            CreatedAt = RandomInstant(HistoryDays)
        }));

    private void AddNotifications(int count, Guid userId)
        => Notifications.AddRange(Enumerable.Range(0, count).Select(index => new Notification
        {
            UserId = userId,
            Type = NotificationType.CardActivated,
            Title = "Title",
            TitleAr = "عنوان",
            Body = $"Body {index}",
            BodyAr = "نص",
            IsRead = index % 2 == 0,
            CreatedAt = RandomInstant(HistoryDays)
        }));
}
