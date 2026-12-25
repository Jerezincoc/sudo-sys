using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using SudoSys.Payroll.Application;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Infrastructure;

public static class PayrollPersistence
{
    /// <summary>Histórico de migrations no schema do próprio módulo.</summary>
    public static DbContextOptionsBuilder UsePayrollNpgsql(
        this DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseNpgsql(connectionString, npgsql =>
            npgsql.MigrationsHistoryTable("__EFMigrationsHistory", PayrollDbContext.Schema));

    public static IServiceCollection AddPayroll(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContext<PayrollDbContext>(options => options.UsePayrollNpgsql(connectionString));
        services.AddScoped<ILegalTableStore, LegalTableStore>();
        services.AddScoped<PayslipPreviewService>();
        services.AddScoped<IRunStore, RunStore>();
        services.AddScoped<PayrollRunService>();
        services.AddScoped<ICalculationStore, CalculationStore>();
        services.AddScoped<PayrollCalculationService>();
        services.AddScoped<IRubricStore, RubricStore>();
        services.AddScoped<RubricService>();
        return services;
    }
}

public sealed class PayrollDbContextFactory : IDesignTimeDbContextFactory<PayrollDbContext>
{
    public PayrollDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PayrollDbContext>();
        options.UsePayrollNpgsql(args.FirstOrDefault() ?? "Host=localhost;Database=sudosys_design;Username=postgres");
        return new PayrollDbContext(options.Options, new NoTenantContext());
    }

    private sealed class NoTenantContext : ITenantContext
    {
        public OfficeId? OfficeId => null;
    }
}
