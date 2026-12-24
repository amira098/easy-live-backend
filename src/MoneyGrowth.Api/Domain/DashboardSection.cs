namespace MoneyGrowth.Api.Domain;

public enum DashboardSectionKind
{
    Summary,
    Report,
    Link
}

public sealed class DashboardSection : BaseEntity
{
    public string Key { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string TitleAr { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public int SortOrder { get; set; }
    public DashboardSectionKind Kind { get; set; }
    public string Target { get; set; } = string.Empty;
}
