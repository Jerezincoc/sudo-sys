using SudoSys.SharedKernel;

namespace SudoSys.Registry.Application;

/// <summary>Empresas que quem pede alcança; nulo em <see cref="Only"/> significa todas as do Escritório.</summary>
public sealed record CompanyAccess(IReadOnlySet<CompanyId>? Only)
{
    public static CompanyAccess All { get; } = new((IReadOnlySet<CompanyId>?)null);

    public bool Allows(CompanyId id) => Only is null || Only.Contains(id);
}

public sealed record Page<T>(IReadOnlyList<T> Items, int Total, int PageNumber, int PageSize);

public sealed record CompanyView(Guid Id, string LegalName, string Cnpj, string Version);

public sealed record EmployeeView(
    Guid Id,
    Guid CompanyId,
    Guid PersonId,
    string Name,
    string Cpf,
    DateOnly AdmissionDate,
    decimal BaseSalary,
    string JobTitle,
    string Version,
    DateOnly? TerminationDate,
    string? TerminationReason);

public sealed record EmploymentDetails(EmployeeView Employee, CompanyView Company);

public sealed record CompanyData(string? LegalName, string? Cnpj);

/// <summary><see cref="EffectiveFrom"/> ("MM/AAAA") só vale na edição, se salário ou cargo mudarem.</summary>
public sealed record EmployeeData(
    string? Name, string? Cpf, DateOnly AdmissionDate, decimal BaseSalary, string? JobTitle,
    string? EffectiveFrom = null);

/// <summary>Um empregado vindo de fora, identificado pela linha de origem.</summary>
public sealed record ImportedEmployee(int Line, EmployeeData Data);

/// <summary>Com algum erro, <see cref="Imported"/> é zero.</summary>
public sealed record EmployeeImport(IReadOnlyList<(int Line, Error Error)> Errors, int Imported);

/// <summary>Data nula remove o desligamento.</summary>
public sealed record TerminationData(DateOnly? Date, string? Reason);

public sealed record LeaveView(
    Guid Id,
    string Reason,
    DateOnly StartDate,
    DateOnly? EndDate,
    int? Days,
    DateOnly? AcquisitionStart,
    DateOnly? AcquisitionEnd,
    int SoldDays,
    string? Note,
    string? CancellationReason);

/// <summary>Do mais recente ao mais antigo, com os cancelados; <see cref="Version"/> é a do vínculo.</summary>
public sealed record LeaveList(string Version, IReadOnlyList<LeaveView> Items);

public sealed record SalaryChangeData(string? EffectiveFrom, decimal BaseSalary, string? JobTitle, string? Reason);

public sealed record SalaryRecordView(
    Guid Id,
    string EffectiveFrom,
    decimal BaseSalary,
    string JobTitle,
    string? Reason,
    Guid? CreatedBy,
    DateTimeOffset CreatedAt);

/// <summary>Do mais recente ao mais antigo; <see cref="Version"/> é a do vínculo.</summary>
public sealed record SalaryHistory(string Version, IReadOnlyList<SalaryRecordView> Items);

/// <summary>
/// Um campo que mudou. <see cref="Source"/>: <c>record</c> (criação e edição do cadastro),
/// <c>salary_correction</c> ou <c>termination</c>.
/// </summary>
public sealed record HistoryEntry(
    DateTimeOffset ChangedAt,
    Guid ChangedBy,
    string Source,
    string RecordType,
    Guid RecordId,
    Guid? CompanyId,
    Guid? EmploymentId,
    string Operation,
    string Field,
    string? Before,
    string? After);

/// <summary>De uma empresa ou, com vínculo e pessoa, de um empregado.</summary>
public sealed record HistoryFilter(CompanyId? CompanyId, Guid? EmploymentId, Guid? PersonId);

public static class RegistryErrors
{
    public static Error CompanyNotFound { get; } = new("company.not_found", "Company not found.");

    public static Error EmployeeNotFound { get; } = new("employee.not_found", "Employee not found.");

    public static Error LeaveNotFound { get; } = new("leave.not_found", "Leave not found.");

    public static Error CnpjInUse { get; } = new("company.cnpj_in_use", "Another company already has this CNPJ.");

    public static Error CpfInUse { get; } = new("person.cpf_in_use", "Another person already has this CPF.");

    public static Error NameMismatch { get; } =
        new("person.name_mismatch", "This CPF is registered with another name.");

    public static Error EmployeeExists { get; } =
        new("employee.already_exists", "This person already has this admission at this company.");

    public static Error AlreadyEmployed { get; } = new(
        "employee_import.already_employed",
        "This CPF already has an employment at this company; import only creates.");

    public static Error RepeatedCpf { get; } =
        new("employee_import.duplicate_cpf", "This CPF appears on an earlier line.");

    public static Error ImportConflict { get; } = new(
        "employee_import.conflict", "Records changed during the import; nothing was saved.");

    public static Error Conflict { get; } =
        new("registry.version_conflict", "The record was changed by another operation; reload and try again.");

    public static Error ScopeForbidden { get; } =
        new("registry.scope_forbidden", "Your company scope does not allow this operation.");

    /// <summary>Recusa sem motivo: o registro que impede a gravação está fora do alcance de quem pede.</summary>
    public static Error Refused { get; } = new("registry.refused", "The data could not be saved.");

    public static Error InvalidPage { get; } =
        new("registry.page.invalid", "Page must be at least 1 and page size between 1 and 200.");
}
