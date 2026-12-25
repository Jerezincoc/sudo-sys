using System.Collections.Frozen;

namespace SudoSys.Identity.Domain;

public static class PermissionCatalog
{
    public static Permission IdentityUsersView { get; } = Create("identity.users.view");
    public static Permission IdentityUsersCreate { get; } = Create("identity.users.create");
    public static Permission IdentityUsersEdit { get; } = Create("identity.users.edit");
    public static Permission IdentityUsersDeactivate { get; } = Create("identity.users.deactivate");
    public static Permission IdentityRolesView { get; } = Create("identity.roles.view");
    public static Permission IdentityRolesManage { get; } = Create("identity.roles.manage");

    // Dívida (PROP-005): o Cadastro deveria declarar as suas em Contracts e a API juntar, mas o
    // catálogo é estático e o Role valida contra ele.
    public static Permission RegistryCompaniesView { get; } = Create("registry.companies.view");
    public static Permission RegistryCompaniesCreate { get; } = Create("registry.companies.create");
    public static Permission RegistryCompaniesEdit { get; } = Create("registry.companies.edit");
    public static Permission RegistryEmployeesView { get; } = Create("registry.employees.view");
    public static Permission RegistryEmployeesCreate { get; } = Create("registry.employees.create");
    public static Permission RegistryEmployeesEdit { get; } = Create("registry.employees.edit");

    /// <summary>Trilha de alterações: valores antigos e autores, além do cadastro atual.</summary>
    public static Permission RegistryHistoryView { get; } = Create("registry.history.view");

    public static Permission PayrollPayslipsView { get; } = Create("payroll.payslips.view");
    public static Permission PayrollRunsView { get; } = Create("payroll.runs.view");
    public static Permission PayrollRunsEdit { get; } = Create("payroll.runs.edit");
    public static Permission PayrollRunsCalculate { get; } = Create("payroll.runs.calculate");
    public static Permission PayrollRunsCheck { get; } = Create("payroll.runs.check");
    public static Permission PayrollHistoryView { get; } = Create("payroll.history.view");
    public static Permission PayrollRubricsView { get; } = Create("payroll.rubrics.view");
    public static Permission PayrollRubricsManage { get; } = Create("payroll.rubrics.manage");

    public static IReadOnlySet<Permission> All { get; } = new[]
    {
        IdentityUsersView,
        IdentityUsersCreate,
        IdentityUsersEdit,
        IdentityUsersDeactivate,
        IdentityRolesView,
        IdentityRolesManage,
        RegistryCompaniesView,
        RegistryCompaniesCreate,
        RegistryCompaniesEdit,
        RegistryEmployeesView,
        RegistryEmployeesCreate,
        RegistryEmployeesEdit,
        RegistryHistoryView,
        PayrollPayslipsView,
        PayrollRunsView,
        PayrollRunsEdit,
        PayrollRunsCalculate,
        PayrollRunsCheck,
        PayrollHistoryView,
        PayrollRubricsView,
        PayrollRubricsManage
    }.ToFrozenSet();

    public static bool Contains(Permission permission) => All.Contains(permission);

    private static Permission Create(string value) => Permission.Create(value).Value;
}
