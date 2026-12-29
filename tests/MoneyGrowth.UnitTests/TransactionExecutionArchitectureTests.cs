using System.Text.RegularExpressions;

namespace MoneyGrowth.UnitTests;

public sealed class TransactionExecutionArchitectureTests
{
    [Fact]
    public void ExplicitTransactionsAreCentralizedInsideExecutionStrategyDelegate()
    {
        DirectoryInfo? repository = new(AppContext.BaseDirectory);
        while (repository is not null &&
            !Directory.Exists(Path.Combine(repository.FullName, "src", "MoneyGrowth.Api")))
        {
            repository = repository.Parent;
        }

        Assert.NotNull(repository);
        string apiRoot = Path.Combine(repository.FullName, "src", "MoneyGrowth.Api");
        string helperPath = Path.GetFullPath(Path.Combine(
            apiRoot,
            "Persistence",
            "ExecutionStrategyTransactionExtensions.cs"));
        string[] sourceFiles = Directory
            .EnumerateFiles(apiRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path =>
                !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var transactionCalls = sourceFiles
            .SelectMany(path => Regex.Matches(
                    File.ReadAllText(path),
                    @"\bBeginTransaction(?:Async)?\s*\(")
                .Select(_ => Path.GetFullPath(path)))
            .ToArray();

        Assert.Equal(2, transactionCalls.Length);
        Assert.All(transactionCalls, path => Assert.Equal(helperPath, path));

        string helper = File.ReadAllText(helperPath);
        Assert.Contains("db.Database.CreateExecutionStrategy()", helper, StringComparison.Ordinal);
        Assert.Contains("strategy.ExecuteAsync(async () =>", helper, StringComparison.Ordinal);
    }
}
