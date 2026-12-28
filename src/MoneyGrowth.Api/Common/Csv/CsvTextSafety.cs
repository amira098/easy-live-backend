namespace MoneyGrowth.Api.Common.Csv;

public static class CsvTextSafety
{
    public static string ProtectFormulaInjection(string value)
        => value.Length > 0 &&
            (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
                ? $"'{value}"
                : value;
}
