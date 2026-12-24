namespace MoneyGrowth.Api.Common.DatabaseCommands;

public enum DatabaseCommandKind
{
    Migrate,
    GenerateIdempotentScript
}

public sealed record DatabaseCommand(DatabaseCommandKind Kind, string? OutputPath);
