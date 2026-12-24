using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using SudoSys.Identity.Infrastructure;
using SudoSys.Payroll.Infrastructure;
using SudoSys.Registry.Infrastructure;

namespace SudoSys.Api.Backup;

/// <summary>As migrations de cada módulo: as que a aplicação conhece e as que o banco tem.</summary>
internal static class ApplicationSchema
{
    public static Dictionary<string, IReadOnlyList<string>> Known(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        return Contexts(scope.ServiceProvider).ToDictionary(
            module => module.Name, module => (IReadOnlyList<string>)[.. module.Context.Database.GetMigrations()]);
    }

    public static async Task<Dictionary<string, IReadOnlyList<string>>> AppliedAsync(
        IServiceProvider services, DbConnection connection, DbTransaction? transaction, CancellationToken token)
    {
        await using var scope = services.CreateAsyncScope();
        var applied = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var (name, context) in Contexts(scope.ServiceProvider))
        {
            context.Database.SetDbConnection(connection);
            await context.Database.UseTransactionAsync(transaction, token);
            // Perguntar por um histórico que não existe aborta a transação e, com ela, a fotografia do pg_dump.
            applied[name] = await HasHistoryAsync(context, token)
                ? [.. await context.Database.GetAppliedMigrationsAsync(token)]
                : [];
        }

        return applied;
    }

    private static async Task<bool> HasHistoryAsync(DbContext context, CancellationToken token)
    {
        var options = RelationalOptionsExtension.Extract(context.GetService<IDbContextOptions>());
        var table = context.GetService<ISqlGenerationHelper>().DelimitIdentifier(
            options.MigrationsHistoryTableName ?? HistoryRepository.DefaultTableName,
            options.MigrationsHistoryTableSchema);
        return await context.Database
            .SqlQuery<bool>($"SELECT to_regclass({table}) IS NOT NULL AS \"Value\"")
            .SingleAsync(token);
    }

    private static (string Name, DbContext Context)[] Contexts(IServiceProvider services) =>
    [
        ("identity", services.GetRequiredService<IdentityDbContext>()),
        ("registry", services.GetRequiredService<RegistryDbContext>()),
        ("payroll", services.GetRequiredService<PayrollDbContext>())
    ];
}
