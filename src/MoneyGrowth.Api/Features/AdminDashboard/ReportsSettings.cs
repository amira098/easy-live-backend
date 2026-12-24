using System.ComponentModel.DataAnnotations;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public sealed class ReportsSettings
{
    [Range(1, 10000000)]
    public int CsvMaxRows { get; set; } = 100000;
}
