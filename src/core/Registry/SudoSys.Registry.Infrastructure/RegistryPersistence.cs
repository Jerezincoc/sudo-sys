using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SudoSys.Registry.Application;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Infrastructure;

public static class RegistryPersistence
{
    /// <summary>Histórico de migrations no schema do próprio módulo.</summary>
    public static DbContextOptionsBuilder UseRegistryNpgsql(
        this DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseNpgsql(connectionString, npgsql =>
            npgsql.MigrationsHistoryTable("__EFMigrationsHistory", RegistryDbContext.Schema));

    public static IServiceCollection AddRegistry(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContext<RegistryDbContext>(options => options.UseRegistryNpgsql(connectionString));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IRegistryStore, RegistryStore>();
        services.AddScoped<RegistryService>();
        return services;
    }
}

public sealed class RegistryDbContextFactory : IDesignTimeDbContextFactory<RegistryDbContext>
{
    public RegistryDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<RegistryDbContext>();
        options.UseRegistryNpgsql(args.FirstOrDefault() ?? "Host=localhost;Database=sudosys_design;Username=postgres");
        return new RegistryDbContext(options.Options, new NoTenantContext());
    }

    private sealed class NoTenantContext : ITenantContext
    {
        public OfficeId? OfficeId => null;
    }
}
