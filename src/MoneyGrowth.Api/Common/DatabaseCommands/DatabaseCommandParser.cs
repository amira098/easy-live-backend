namespace MoneyGrowth.Api.Common.DatabaseCommands;

public static class DatabaseCommandParser
{
    public static DatabaseCommand? Parse(string[] arguments)
    {
        if (arguments.Length == 0)
        {
            return null;
        }

        if (string.Equals(arguments[0], "--migrate", StringComparison.Ordinal))
        {
            return new DatabaseCommand(DatabaseCommandKind.Migrate, null);
        }

        if (string.Equals(arguments[0], "--generate-idempotent-script", StringComparison.Ordinal))
        {
            string? outputPath = arguments.Length > 1 ? arguments[1] : null;
            return new DatabaseCommand(DatabaseCommandKind.GenerateIdempotentScript, outputPath);
        }

        return null;
    }
}
