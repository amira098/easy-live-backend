using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using MoneyGrowth.Api.Common.DatabaseCommands;

namespace MoneyGrowth.UnitTests;

public sealed class DatabaseCommandTests
{
    [Fact]
    public void Parse_NoArguments_ReturnsNull()
    {
        Assert.Null(DatabaseCommandParser.Parse([]));
    }

    [Theory]
    [InlineData("--unknown")]
    [InlineData("--MIGRATE")]
    [InlineData("--environment", "Testing", "--migrate")]
    public void Parse_UnknownOrNotFirstArguments_ReturnsNull(params string[] arguments)
    {
        Assert.Null(DatabaseCommandParser.Parse(arguments));
    }

    [Fact]
    public void Parse_MigrateFirst_ReturnsMigrateCommand()
    {
        DatabaseCommand? command = DatabaseCommandParser.Parse(
            ["--migrate", "--environment", "Testing"]);

        Assert.NotNull(command);
        Assert.Equal(DatabaseCommandKind.Migrate, command.Kind);
        Assert.Null(command.OutputPath);
    }

    [Fact]
    public void Parse_GenerateScriptWithPath_ReturnsGenerateCommand()
    {
        DatabaseCommand? command = DatabaseCommandParser.Parse(
            ["--generate-idempotent-script", "artifacts/migrations.sql"]);

        Assert.NotNull(command);
        Assert.Equal(DatabaseCommandKind.GenerateIdempotentScript, command.Kind);
        Assert.Equal("artifacts/migrations.sql", command.OutputPath);
    }

    [Fact]
    public void Parse_GenerateScriptWithoutPath_ReturnsCommandWithMissingPath()
    {
        DatabaseCommand? command = DatabaseCommandParser.Parse(
            ["--generate-idempotent-script"]);

        Assert.NotNull(command);
        Assert.Equal(DatabaseCommandKind.GenerateIdempotentScript, command.Kind);
        Assert.Null(command.OutputPath);
    }

    [Fact]
    public void TestingEnvironment_DisablesDatabaseCommandMode()
    {
        var environment = new TestHostEnvironment
        {
            EnvironmentName = Environments.Staging
        };
        Assert.True(Program.IsDatabaseCommandModeEnabled(environment));

        environment.EnvironmentName = "Testing";
        Assert.False(Program.IsDatabaseCommandModeEnabled(environment));
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "MoneyGrowth.UnitTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
