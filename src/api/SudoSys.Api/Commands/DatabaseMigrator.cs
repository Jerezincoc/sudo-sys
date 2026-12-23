using Microsoft.EntityFrameworkCore;
using SudoSys.Identity.Infrastructure;
using SudoSys.Payroll.Infrastructure;
using SudoSys.Registry.Infrastructure;

namespace SudoSys.Api.Commands;

public static class DatabaseMigrator
{
    /// <summary>Aplica as migrations de todos os módulos (PROP-002: nunca sozinho fora de Development).</summary>
    public static async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync(cancellationToken);
        await scope.ServiceProvider.GetRequiredService<RegistryDbContext>().Database.MigrateAsync(cancellationToken);
        await scope.ServiceProvider.GetRequiredService<PayrollDbContext>().Database.MigrateAsync(cancellationToken);
    }
}
