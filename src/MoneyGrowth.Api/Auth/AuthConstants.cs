namespace MoneyGrowth.Api.Auth;

public static class Roles
{
    public const string Admin = "Admin";
    public const string User = "User";
    public const string Provider = "Provider";
    public const string Cashier = "Cashier";
}

public static class Policies
{
    public const string AdminOnly = "AdminOnly";
    public const string ProviderOnly = "ProviderOnly";
    public const string CashierOnly = "CashierOnly";
    public const string ProviderOrAdmin = "ProviderOrAdmin";
}
