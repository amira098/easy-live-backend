using MoneyGrowth.Api.Common.Errors;

namespace MoneyGrowth.Api.Common.DatabaseCommands;

public static class DatabaseConflictMapper
{
    public static AppException Map(
        Exception exception,
        string codePrefix,
        string conflictMessage)
    {
        if (DatabaseExceptionClassifier.IsDeadlock(exception))
        {
            return new ServiceUnavailableException(
                "The database operation is temporarily unavailable. Retry later.",
                $"{codePrefix}_unavailable",
                1);
        }

        return new ConflictException(
            conflictMessage,
            $"{codePrefix}_conflict");
    }
}
