using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Common.DatabaseCommands;

public static class DatabaseCommandExecutor
{
    public static async Task ExecuteAsync(
        DatabaseCommand command,
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken = default)
    {
        AppDbContext db = serviceProvider.GetRequiredService<AppDbContext>();

        switch (command.Kind)
        {
            case DatabaseCommandKind.Migrate:
                await db.Database.MigrateAsync(cancellationToken);
                break;

            case DatabaseCommandKind.GenerateIdempotentScript:
                if (string.IsNullOrWhiteSpace(command.OutputPath))
                {
                    throw new ArgumentException(
                        "The --generate-idempotent-script command requires an output path.",
                        nameof(command));
                }

                string script = db.GetService<IMigrator>().GenerateScript(
                    options: MigrationsSqlGenerationOptions.Idempotent);
                string fullPath = Path.GetFullPath(command.OutputPath);
                await File.WriteAllTextAsync(fullPath, script, Encoding.UTF8, cancellationToken);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(command), command.Kind, "Unknown database command.");
        }
    }
}
