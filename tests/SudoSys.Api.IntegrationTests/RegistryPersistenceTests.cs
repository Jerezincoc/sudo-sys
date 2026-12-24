using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SudoSys.Registry.Application;
using SudoSys.Registry.Domain;
using SudoSys.Registry.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class RegistryPersistenceTests(PostgreSql database)
{
    private static readonly Guid Actor = Guid.NewGuid();

    private static readonly EmployeeData Employee =
        new("Pessoa de Teste", "12345678909", new DateOnly(2026, 3, 2), 2500.50m, "Auxiliar");

    [Fact]
    public async Task AnotherOfficeSeesAndWritesNothing()
    {
        var registry = await NewDatabaseAsync();
        var first = new Tenant(OfficeId.New());
        var second = new Tenant(OfficeId.New());
        var company = (await registry.RunAsync(first, service => service.CreateCompanyAsync(
            CompanyAccess.All, Actor, new CompanyData("Empresa Um", "12ABC34501DE35"), default))).Value;
        var employee = (await registry.RunAsync(first, service => service.CreateEmployeeAsync(
            CompanyAccess.All, Actor, company.Id, Employee, default))).Value;

        var companies = await registry.RunAsync(second, service => service.ListCompaniesAsync(CompanyAccess.All, 1, 50, default));
        var employees = await registry.RunAsync(second, service => service.ListEmployeesAsync(CompanyAccess.All, null, 1, 50, default));
        var editCompany = await registry.RunAsync(second, service => service.EditCompanyAsync(
            CompanyAccess.All, Actor, company.Id, new CompanyData("Invasor", "12ABC34501DE35"), company.Version, default));
        var hire = await registry.RunAsync(second, service => service.CreateEmployeeAsync(
            CompanyAccess.All, Actor, company.Id, Employee, default));
        var editEmployee = await registry.RunAsync(second, service => service.EditEmployeeAsync(
            CompanyAccess.All, Actor, employee.Id, Employee, employee.Version, default));

        Assert.Empty(companies.Value.Items);
        Assert.Empty(employees.Value.Items);
        Assert.Equal(RegistryErrors.CompanyNotFound, editCompany.Error);
        Assert.Equal(RegistryErrors.CompanyNotFound, hire.Error);
        Assert.Equal(RegistryErrors.EmployeeNotFound, editEmployee.Error);

        await using var context = registry.Context(second);
        context.Add(Company.Create(first.OfficeId!.Value, "Intrusa", Cnpj.Create("11222333000181").Value).Value);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task QueriesWithoutACurrentOfficeFail()
    {
        var registry = await NewDatabaseAsync();
        await using var context = registry.Context(new Tenant(null));

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.Set<Company>().ToListAsync());
    }

    [Fact]
    public async Task DatabaseRefusesAnEmploymentAcrossOffices()
    {
        var registry = await NewDatabaseAsync();
        var first = new Tenant(OfficeId.New());
        var company = (await registry.RunAsync(first, service => service.CreateCompanyAsync(
            CompanyAccess.All, Actor, new CompanyData("Empresa Um", "12ABC34501DE35"), default))).Value;
        var employee = (await registry.RunAsync(first, service => service.CreateEmployeeAsync(
            CompanyAccess.All, Actor, company.Id, Employee, default))).Value;

        var exception = await Assert.ThrowsAsync<PostgresException>(() => PostgreSql.ExecuteAsync(
            registry.ConnectionString,
            $"UPDATE registry.employments SET office_id = '{Guid.NewGuid()}' WHERE id = '{employee.Id}'"));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, exception.SqlState);
    }

    [Fact]
    public async Task PersonIsReusedAcrossCompaniesAndDuplicatesAreRefused()
    {
        var registry = await NewDatabaseAsync();
        var office = new Tenant(OfficeId.New());
        Task<Result<CompanyView>> Create(string name, string cnpj) => registry.RunAsync(
            office, service => service.CreateCompanyAsync(CompanyAccess.All, Actor, new CompanyData(name, cnpj), default));
        Task<Result<EmployeeView>> Hire(Guid company, EmployeeData data) => registry.RunAsync(
            office, service => service.CreateEmployeeAsync(CompanyAccess.All, Actor, company, data, default));
        var one = (await Create("Empresa Um", "12ABC34501DE35")).Value;
        var two = (await Create("Empresa Dois", "11222333000181")).Value;

        var first = await Hire(one.Id, Employee);
        var second = await Hire(two.Id, Employee with { Name = "pessoa de teste" });

        Assert.Equal(first.Value.PersonId, second.Value.PersonId);
        Assert.Equal(RegistryErrors.EmployeeExists, (await Hire(one.Id, Employee)).Error);
        Assert.Equal(RegistryErrors.NameMismatch, (await Hire(two.Id, Employee with { Name = "Outro Nome" })).Error);
        Assert.Equal(RegistryErrors.CnpjInUse, (await Create("Repetida", "12.ABC.345/01DE-35")).Error);
    }

    [Fact]
    public async Task RestrictedScopeHidesOtherCompaniesAndProtectsSharedPersonalData()
    {
        var registry = await NewDatabaseAsync();
        var office = new Tenant(OfficeId.New());
        Task<Result<CompanyView>> Create(string name, string cnpj) => registry.RunAsync(
            office, service => service.CreateCompanyAsync(CompanyAccess.All, Actor, new CompanyData(name, cnpj), default));
        var mine = (await Create("Minha", "12ABC34501DE35")).Value;
        var other = (await Create("Alheia", "11222333000181")).Value;
        var shared = (await registry.RunAsync(office, service => service.CreateEmployeeAsync(
            CompanyAccess.All, Actor, mine.Id, Employee, default))).Value;
        await registry.RunAsync(office, service => service.CreateEmployeeAsync(CompanyAccess.All, Actor, other.Id, Employee, default));
        var limited = new CompanyAccess(new HashSet<CompanyId> { CompanyId.From(mine.Id).Value });

        var companies = await registry.RunAsync(office, service => service.ListCompaniesAsync(limited, 1, 50, default));
        var employees = await registry.RunAsync(office, service => service.ListEmployeesAsync(limited, null, 1, 50, default));
        var create = await registry.RunAsync(office, service => service.CreateCompanyAsync(
            limited, Actor, new CompanyData("Nova", "11222333000181"), default));
        // O segundo vínculo avançou a versão da pessoa: a edição parte da leitura atual.
        shared = Assert.Single(employees.Value.Items);
        var rename = await registry.RunAsync(office, service => service.EditEmployeeAsync(
            limited, Actor, shared.Id, Employee with { Name = "Renomeada" }, shared.Version, default));
        var raise = await registry.RunAsync(office, service => service.EditEmployeeAsync(
            limited, Actor, shared.Id, Employee with { BaseSalary = 3000m }, shared.Version, default));

        Assert.Equal([mine.Id], companies.Value.Items.Select(company => company.Id));
        Assert.Equal([shared.Id], employees.Value.Items.Select(employee => employee.Id));
        Assert.Equal(RegistryErrors.ScopeForbidden, create.Error);
        Assert.Equal(RegistryErrors.ScopeForbidden, rename.Error);
        Assert.Equal(3000m, raise.Value.BaseSalary);
    }

    [Fact]
    public async Task RestrictedScopeGetsOneGenericErrorForRecordsItCannotSee()
    {
        var registry = await NewDatabaseAsync();
        var office = new Tenant(OfficeId.New());
        Task<Result<CompanyView>> Create(string name, string cnpj) => registry.RunAsync(
            office, service => service.CreateCompanyAsync(CompanyAccess.All, Actor, new CompanyData(name, cnpj), default));
        Task<Result<EmployeeView>> Hire(CompanyAccess access, Guid company, EmployeeData data) => registry.RunAsync(
            office, service => service.CreateEmployeeAsync(access, Actor, company, data, default));
        var mine = (await Create("Minha", "12ABC34501DE35")).Value;
        await Create("Alheia", "11222333000181");
        var other = (await registry.RunAsync(office, service => service.ListCompaniesAsync(CompanyAccess.All, 1, 50, default)))
            .Value.Items.Single(company => company.Id != mine.Id);
        var hidden = Employee with { Name = "Pessoa Oculta", Cpf = "11144477735" };
        await Hire(CompanyAccess.All, other.Id, hidden);
        var visible = (await Hire(CompanyAccess.All, mine.Id, Employee)).Value;
        var limited = new CompanyAccess(new HashSet<CompanyId> { CompanyId.From(mine.Id).Value });

        var mismatch = await Hire(limited, mine.Id, hidden with { Name = "Chute" });
        var cpfTaken = await registry.RunAsync(office, service => service.EditEmployeeAsync(
            limited, Actor, visible.Id, Employee with { Cpf = hidden.Cpf }, visible.Version, default));
        var cnpjTaken = await registry.RunAsync(office, service => service.EditCompanyAsync(
            limited, Actor, mine.Id, new CompanyData("Minha", other.Cnpj), mine.Version, default));
        // O que está ao alcance continua com o erro específico.
        var visibleMismatch = await Hire(limited, mine.Id, Employee with { Name = "Chute" });

        Assert.Equal(RegistryErrors.Refused, mismatch.Error);
        Assert.Equal(RegistryErrors.Refused, cpfTaken.Error);
        Assert.Equal(RegistryErrors.Refused, cnpjTaken.Error);
        Assert.Equal(RegistryErrors.NameMismatch, visibleMismatch.Error);
    }

    [Fact]
    public async Task EditingFromAStaleVersionIsRefused()
    {
        var registry = await NewDatabaseAsync();
        var office = new Tenant(OfficeId.New());
        var company = (await registry.RunAsync(office, service => service.CreateCompanyAsync(
            CompanyAccess.All, Actor, new CompanyData("Empresa Um", "12ABC34501DE35"), default))).Value;
        Task<Result<CompanyView>> Rename(string name) => registry.RunAsync(office, service => service.EditCompanyAsync(
            CompanyAccess.All, Actor, company.Id, new CompanyData(name, company.Cnpj), company.Version, default));

        var first = await Rename("Primeira");
        var stale = await Rename("Segunda");

        Assert.NotEqual(company.Version, first.Value.Version);
        Assert.Equal(RegistryErrors.Conflict, stale.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RenamingAPersonConflictsWithAnEmploymentCreatedOutOfReachMeanwhile(bool imported)
    {
        var registry = await NewDatabaseAsync();
        var office = new Tenant(OfficeId.New());
        Task<Result<CompanyView>> Create(string name, string cnpj) => registry.RunAsync(
            office, service => service.CreateCompanyAsync(CompanyAccess.All, Actor, new CompanyData(name, cnpj), default));
        var mine = (await Create("Minha", "12ABC34501DE35")).Value;
        var other = (await Create("Alheia", "11222333000181")).Value;
        var employee = (await registry.RunAsync(office, service => service.CreateEmployeeAsync(
            CompanyAccess.All, Actor, mine.Id, Employee, default))).Value;
        var limited = new CompanyAccess(new HashSet<CompanyId> { CompanyId.From(mine.Id).Value });
        var hired = false;
        async Task HireAsync() => hired = imported
            ? (await registry.RunAsync(office, service => service.ImportEmployeesAsync(
                CompanyAccess.All, Actor, other.Id, [new ImportedEmployee(2, Employee)], commit: true, default)))
                .Value.Imported == 1
            : (await registry.RunAsync(office, service => service.CreateEmployeeAsync(
                CompanyAccess.All, Actor, other.Id, Employee, default))).IsSuccess;

        // O outro usuário cria o vínculo depois de a edição ter conferido o alcance e antes de gravar.
        var rename = await registry.RunInterleavedAsync(
            office,
            nameof(IRegistryStore.IsEmployedOutsideAsync),
            HireAsync,
            service => service.EditEmployeeAsync(
                limited, Actor, employee.Id, Employee with { Name = "Renomeada" }, employee.Version, default));

        Assert.True(hired);
        Assert.Equal(RegistryErrors.Conflict, rename.Error);
        var listed = await registry.RunAsync(
            office, service => service.ListEmployeesAsync(CompanyAccess.All, other.Id, 1, 50, default));
        Assert.Equal(Employee.Name, Assert.Single(listed.Value.Items).Name);
    }

    private async Task<Registry> NewDatabaseAsync()
    {
        var registry = new Registry(await database.CreateEmptyDatabaseAsync());
        await using var context = registry.Context(new Tenant(null));
        await context.Database.MigrateAsync();
        return registry;
    }

    private sealed record Tenant(OfficeId? OfficeId) : ITenantContext;

    private sealed class Registry(string connectionString)
    {
        public string ConnectionString { get; } = connectionString;

        public RegistryDbContext Context(ITenantContext tenant)
        {
            var options = new DbContextOptionsBuilder<RegistryDbContext>();
            options.UseRegistryNpgsql(ConnectionString);
            return new RegistryDbContext(options.Options, tenant);
        }

        public async Task<T> RunAsync<T>(ITenantContext tenant, Func<RegistryService, Task<T>> action)
        {
            var services = new ServiceCollection().AddScoped(_ => tenant).AddRegistry(ConnectionString);
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            return await action(scope.ServiceProvider.GetRequiredService<RegistryService>());
        }

        /// <summary>Roda <paramref name="meanwhile"/> logo depois da consulta indicada da ação.</summary>
        public async Task<T> RunInterleavedAsync<T>(
            ITenantContext tenant, string after, Func<Task> meanwhile, Func<RegistryService, Task<T>> action)
        {
            var services = new ServiceCollection().AddScoped(_ => tenant).AddRegistry(ConnectionString);
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var store = DispatchProxy.Create<IRegistryStore, Interleaving>();
            var proxy = (Interleaving)(object)store;
            proxy.Target = scope.ServiceProvider.GetRequiredService<IRegistryStore>();
            proxy.After = after;
            proxy.Meanwhile = meanwhile;
            return await action(new RegistryService(store, TimeProvider.System));
        }
    }

    public class Interleaving : DispatchProxy
    {
        internal IRegistryStore Target { get; set; } = null!;

        internal string After { get; set; } = string.Empty;

        internal Func<Task> Meanwhile { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(Target, args);
            return targetMethod.Name == After ? ThenMeanwhileAsync((Task<bool>)result!) : result;
        }

        private async Task<bool> ThenMeanwhileAsync(Task<bool> query)
        {
            var value = await query;
            await Meanwhile();
            return value;
        }
    }
}
