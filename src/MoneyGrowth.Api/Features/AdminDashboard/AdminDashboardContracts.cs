using System.Globalization;
using System.Reflection;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Domain;

namespace MoneyGrowth.Api.Features.AdminDashboard;

/// <summary>Summary metric with an explicit unit and total for the full selected date range.</summary>
public sealed record DashboardTopList<T>(
    string Metric,
    string Unit,
    decimal Total,
    IReadOnlyList<T> Items);

/// <summary>One provider ranked by completed redeemed value.</summary>
public sealed record TopProviderMetric(
    Guid ProviderId,
    string ProviderName,
    decimal RedeemedValue,
    int RedemptionCount);

/// <summary>One category ranked by completed redeemed value.</summary>
public sealed record TopCategoryMetric(
    Guid CategoryId,
    string CategoryName,
    decimal RedeemedValue,
    int RedemptionCount);

/// <summary>One plan ranked by activated-card count, with revenue for context.</summary>
public sealed record TopPlanMetric(
    Guid PlanId,
    string PlanName,
    int ActivatedCardCount,
    decimal Revenue);

/// <summary>Balance total for one entitlement kind and category. Service units remain separate from currency.</summary>
public sealed record BalanceKindTotal(
    CardPlanEntitlementKind Kind,
    Guid? CategoryId,
    string CategoryName,
    string Unit,
    decimal RemainingAmount);

/// <summary>Card sales split into pending activations and activated sales.</summary>
public sealed record PendingSalesMetric(int Count, decimal Amount);

/// <summary>Admin dashboard metrics for the selected Cairo date range and current liabilities.</summary>
public sealed record AdminDashboardResponse(
    DateOnly From,
    DateOnly To,
    DateTimeOffset AsOf,
    int NewUsers,
    PendingSalesMetric PendingSales,
    int ActivatedCardsSold,
    decimal Revenue,
    decimal TotalRedeemedValue,
    int RedemptionCount,
    decimal RedeemedFromCancelledCards,
    int ActiveProviders,
    DashboardTopList<TopProviderMetric> TopProviders,
    DashboardTopList<TopCategoryMetric> TopCategories,
    DashboardTopList<TopPlanMetric> TopPlans,
    IReadOnlyList<BalanceKindTotal> OutstandingLiability,
    int CardsExpiringInNext30Days,
    IReadOnlyList<BalanceKindTotal> ExpiringLiabilityInNext30Days);

/// <summary>Editable dashboard section content. Key, kind, and target are immutable.</summary>
public sealed record DashboardSectionUpdateRequest(
    string Title,
    string TitleAr,
    bool IsEnabled,
    int SortOrder);

/// <summary>Dashboard section returned to the admin client.</summary>
public sealed record DashboardSectionResponse(
    Guid Id,
    string Key,
    string Title,
    string TitleAr,
    bool IsEnabled,
    int SortOrder,
    DashboardSectionKind Kind,
    string Target);

/// <summary>Shared report metadata. Dates are inclusive Cairo calendar dates; timestamps are UTC.</summary>
public sealed record ReportMetadata(
    DateOnly? From,
    DateOnly? To,
    DateTimeOffset? AsOf,
    string? DateFilter);

/// <summary>Named report total with a unit so monetary values and card counts are explicit.</summary>
public sealed record ReportMetricTotal(string Metric, string Unit, decimal Value);

/// <summary>Stable paged response for admin reports.</summary>
public sealed record AdminReportPage<T>(
    ReportMetadata Metadata,
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<ReportMetricTotal> Totals);

/// <summary>One activated-card sales aggregate for a plan, category, and Cairo calendar day.</summary>
public sealed record SalesReportRow(
    DateOnly Day,
    Guid PlanGroupId,
    string PlanGroupName,
    Guid PlanId,
    string PlanName,
    Guid? CategoryId,
    string CategoryName,
    int ActivatedCardCount,
    decimal Revenue);

/// <summary>One redemption aggregate across provider, branch, category, cashier, status, and Cairo day.</summary>
public sealed record RedemptionReportRow(
    DateOnly Day,
    Guid ProviderId,
    string ProviderName,
    Guid BranchId,
    string BranchName,
    Guid CategoryId,
    string CategoryName,
    Guid CashierUserId,
    RedemptionStatus Status,
    int RedemptionCount,
    decimal RedeemedValue);

/// <summary>Current remaining balance for one user-card balance.</summary>
public sealed record BalanceReportRow(
    Guid UserId,
    string UserDisplayName,
    string UserEmail,
    Guid CardId,
    string PlanName,
    Guid BalanceId,
    CardPlanEntitlementKind Kind,
    Guid? CategoryId,
    string CategoryName,
    decimal RemainingAmount,
    DateTimeOffset? ExpiresAt);

/// <summary>One card expiring in the selected window with separate remaining amounts per balance kind.</summary>
public sealed record ExpiringCardReportRow(
    Guid CardId,
    Guid UserId,
    string UserDisplayName,
    string UserEmail,
    string PlanName,
    DateTimeOffset ExpiresAt,
    int DaysUntilExpiry,
    IReadOnlyList<BalanceKindTotal> RemainingBalances);

/// <summary>Settlement totals grouped by provider and status.</summary>
public sealed record SettlementSummaryReportRow(
    Guid ProviderId,
    string ProviderName,
    SettlementStatus Status,
    int SettlementCount,
    decimal GrossAmount,
    decimal CommissionAmount,
    decimal NetAmount,
    decimal UnpaidAmountOwed);

/// <summary>One audit record returned to administrators.</summary>
public sealed record AdminAuditLogResponse(
    Guid Id,
    Guid AdminUserId,
    string Action,
    string EntityType,
    Guid EntityId,
    string DetailsJson,
    DateTimeOffset CreatedAt);

/// <summary>Optional shared date and resource filters for admin reports.</summary>
public sealed record AdminReportFilters(
    DateOnly? From,
    DateOnly? To,
    int? Page,
    int? PageSize,
    Guid? ProviderId = null,
    Guid? BranchId = null,
    Guid? CategoryId = null,
    Guid? CashierUserId = null,
    Guid? UserId = null,
    CardPlanEntitlementKind? Kind = null,
    SettlementStatus? Status = null,
    decimal? MinAmount = null,
    bool IncludeReversed = false,
    bool IncludeExpired = false,
    bool IncludeEmpty = false,
    int? Days = null,
    RedemptionStatus? RedemptionStatus = null);

/// <summary>One user's wallet ledger entry in the admin user profile.</summary>
public sealed record AdminUserLedgerEntryResponse(
    Guid Id,
    Guid CardId,
    string PlanName,
    CardPlanEntitlementKind Kind,
    LedgerEntryType Type,
    decimal Amount,
    decimal BalanceAfter,
    string ReferenceType,
    Guid ReferenceId,
    string? Note,
    DateTimeOffset CreatedAt);

/// <summary>Card counts returned in an admin user profile.</summary>
public sealed record AdminUserCardSummary(
    int Total,
    int PendingPayment,
    int Active,
    int Expired,
    int Cancelled);

/// <summary>Recent redemption shown in an admin user profile.</summary>
public sealed record AdminUserRedemptionSummary(
    Guid Id,
    DateTimeOffset CreatedAt,
    string ProviderName,
    string BranchName,
    decimal TotalAmount,
    RedemptionStatus Status);

/// <summary>Admin-visible user with no credential or token fields.</summary>
public sealed record AdminUserResponse(
    Guid Id,
    string Email,
    string? DisplayName,
    string? PhoneNumber,
    bool IsActive,
    DateTimeOffset CreatedAt,
    IReadOnlyList<string> Roles);

/// <summary>One-time temporary password returned after an administrator resets a user password.</summary>
public sealed record ResetUserPasswordResponse(string TemporaryPassword);

/// <summary>Admin-visible user profile, cards summary, and recent redemptions.</summary>
public sealed record AdminUserDetailsResponse(
    AdminUserResponse User,
    AdminUserCardSummary Cards,
    IReadOnlyList<AdminUserRedemptionSummary> LastRedemptions);

/// <summary>Reason required when disabling a user account.</summary>
public sealed record DisableUserRequest(string Reason);

/// <summary>Allowed non-provider, non-cashier roles to assign through admin user management.</summary>
public sealed record SetUserRolesRequest(IReadOnlyList<string> Roles);

/// <summary>One user-ledger row returned by the admin user ledger endpoint.</summary>
public sealed record AdminUserLedgerResponse(
    IReadOnlyList<AdminUserLedgerEntryResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);

/// <summary>Query parameters shared by report endpoints; report-specific filters are optional.</summary>
public sealed record AdminReportQuery
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public int? Page { get; init; }
    public int? PageSize { get; init; }
    public string Format { get; init; } = "json";
    public Guid? ProviderId { get; init; }
    public Guid? BranchId { get; init; }
    public Guid? CategoryId { get; init; }
    public Guid? CashierUserId { get; init; }
    public Guid? UserId { get; init; }
    public CardPlanEntitlementKind? Kind { get; init; }
    public SettlementStatus? Status { get; init; }
    public RedemptionStatus? RedemptionStatus { get; init; }
    public decimal? MinAmount { get; init; }
    public bool IncludeReversed { get; init; }
    public bool IncludeExpired { get; init; }
    public bool IncludeEmpty { get; init; }
    public int? Days { get; init; }

    public static ValueTask<AdminReportQuery> BindAsync(
        HttpContext context,
        ParameterInfo parameter)
    {
        IQueryCollection query = context.Request.Query;
        var result = new AdminReportQuery
        {
            From = ParseDate(query, "from"),
            To = ParseDate(query, "to"),
            Page = ParseInt(query, "page"),
            PageSize = ParseInt(query, "pageSize"),
            Format = query["format"].FirstOrDefault() ?? "json",
            ProviderId = ParseGuid(query, "providerId"),
            BranchId = ParseGuid(query, "branchId"),
            CategoryId = ParseGuid(query, "categoryId"),
            CashierUserId = ParseGuid(query, "cashierUserId"),
            UserId = ParseGuid(query, "userId"),
            Kind = ParseEnum<CardPlanEntitlementKind>(query, "kind"),
            Status = context.Request.Path.Value?.EndsWith(
                "/settlements-summary",
                StringComparison.OrdinalIgnoreCase) == true
                ? ParseEnum<SettlementStatus>(query, "status")
                : null,
            RedemptionStatus = context.Request.Path.Value?.EndsWith(
                "/redemptions",
                StringComparison.OrdinalIgnoreCase) == true
                ? ParseEnum<RedemptionStatus>(query, "status")
                : null,
            MinAmount = ParseDecimal(query, "minAmount"),
            IncludeReversed = ParseBool(query, "includeReversed"),
            IncludeExpired = ParseBool(query, "includeExpired"),
            IncludeEmpty = ParseBool(query, "includeEmpty"),
            Days = ParseInt(query, "days")
        };
        return ValueTask.FromResult(result);
    }

    public AdminReportFilters ToFilters()
        => new(
            From,
            To,
            Page,
            PageSize,
            ProviderId,
            BranchId,
            CategoryId,
            CashierUserId,
            UserId,
            Kind,
            Status,
            MinAmount,
            IncludeReversed,
            IncludeExpired,
            IncludeEmpty,
            Days,
            RedemptionStatus);

    private static DateOnly? ParseDate(IQueryCollection query, string name)
    {
        string? value = query[name].FirstOrDefault();
        if (value is null)
        {
            return null;
        }

        if (!DateOnly.TryParseExact(
            value,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out DateOnly parsed))
        {
            throw InvalidParameter(name, "must use yyyy-MM-dd.");
        }

        return parsed;
    }

    private static int? ParseInt(IQueryCollection query, string name)
    {
        string? value = query[name].FirstOrDefault();
        if (value is null)
        {
            return null;
        }

        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
        {
            throw InvalidParameter(name, "must be an integer.");
        }

        return parsed;
    }

    private static Guid? ParseGuid(IQueryCollection query, string name)
    {
        string? value = query[name].FirstOrDefault();
        if (value is null)
        {
            return null;
        }

        if (!Guid.TryParse(value, out Guid parsed))
        {
            throw InvalidParameter(name, "must be a GUID.");
        }

        return parsed;
    }

    private static TEnum? ParseEnum<TEnum>(IQueryCollection query, string name)
        where TEnum : struct, Enum
    {
        string? value = query[name].FirstOrDefault();
        if (value is null)
        {
            return null;
        }

        if (!Enum.TryParse(value, ignoreCase: true, out TEnum parsed) || !Enum.IsDefined(parsed))
        {
            throw InvalidParameter(name, "contains an unsupported value.");
        }

        return parsed;
    }

    private static decimal? ParseDecimal(IQueryCollection query, string name)
    {
        string? value = query[name].FirstOrDefault();
        if (value is null)
        {
            return null;
        }

        if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed))
        {
            throw InvalidParameter(name, "must be a decimal number.");
        }

        return parsed;
    }

    private static bool ParseBool(IQueryCollection query, string name)
    {
        string? value = query[name].FirstOrDefault();
        if (value is null)
        {
            return false;
        }

        if (!bool.TryParse(value, out bool parsed))
        {
            throw InvalidParameter(name, "must be true or false.");
        }

        return parsed;
    }

    private static AppException InvalidParameter(string name, string detail)
        => new(
            StatusCodes.Status400BadRequest,
            "Invalid report query",
            $"Query parameter '{name}' {detail}");
}
