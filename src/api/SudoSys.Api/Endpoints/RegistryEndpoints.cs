using System.Text.Json.Serialization;
using SudoSys.Api.Security;
using SudoSys.Identity.Domain;
using SudoSys.Registry.Application;
using SudoSys.Registry.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Api.Endpoints;

public sealed class CompanyRequest
{
    public string? LegalName { get; init; }

    public string? Cnpj { get; init; }

    /// <summary>Só na edição: a versão lida.</summary>
    public string? Version { get; init; }

    internal CompanyData Data() => new(LegalName, Cnpj);
}

public sealed class EmployeeRequest
{
    /// <summary>Só na criação.</summary>
    public Guid CompanyId { get; init; }

    public string? Name { get; init; }

    public string? Cpf { get; init; }

    public DateOnly AdmissionDate { get; init; }

    public decimal BaseSalary { get; init; }

    public string? JobTitle { get; init; }

    /// <summary>Só na edição: a partir de que mês ("MM/AAAA") vale o novo salário ou cargo.</summary>
    public string? EffectiveFrom { get; init; }

    /// <summary>Só na edição: a versão lida.</summary>
    public string? Version { get; init; }

    internal EmployeeData Data() => new(Name, Cpf, AdmissionDate, BaseSalary, JobTitle, EffectiveFrom);
}

public sealed class SalaryChangeRequest
{
    /// <summary>"MM/AAAA".</summary>
    public string? EffectiveFrom { get; init; }

    public decimal BaseSalary { get; init; }

    public string? JobTitle { get; init; }

    public string? Reason { get; init; }

    /// <summary>A versão lida do empregado ou do histórico.</summary>
    public string? Version { get; init; }

    internal SalaryChangeData Data() => new(EffectiveFrom, BaseSalary, JobTitle, Reason);
}

public sealed class TerminationRequest
{
    /// <summary>Nula remove o desligamento. O campo é obrigatório: omiti-lo não apaga nada.</summary>
    [JsonRequired]
    public DateOnly? TerminationDate { get; init; }

    public string? Reason { get; init; }

    /// <summary>A versão lida do empregado.</summary>
    public string? Version { get; init; }

    internal TerminationData Data() => new(TerminationDate, Reason);
}

public sealed class LeaveRequest
{
    /// <summary>Código da Tabela 18 do eSocial.</summary>
    public string? Reason { get; init; }

    [JsonRequired]
    public DateOnly StartDate { get; init; }

    public DateOnly? EndDate { get; init; }

    public DateOnly? AcquisitionStart { get; init; }

    public DateOnly? AcquisitionEnd { get; init; }

    public int SoldDays { get; init; }

    public string? Note { get; init; }

    /// <summary>A versão lida do empregado ou da lista.</summary>
    public string? Version { get; init; }

    internal LeaveData Data() =>
        new(Reason, StartDate, EndDate, AcquisitionStart, AcquisitionEnd, SoldDays, Note);
}

public sealed class LeaveCancellationRequest
{
    public string? Reason { get; init; }

    public string? Version { get; init; }
}

public static class RegistryEndpoints
{
    public static void MapRegistry(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/companies", async (
                RegistryService registry, HttpContext http, CancellationToken cancellationToken,
                int page = 1, int pageSize = 50) =>
            Respond(await registry.ListCompaniesAsync(http.CompanyAccess(), page, pageSize, cancellationToken), Paged))
            .RequirePermission(PermissionCatalog.RegistryCompaniesView);

        routes.MapPost("/companies", async (
                CompanyRequest request, RegistryService registry, HttpContext http,
                CancellationToken cancellationToken) =>
            Respond(
                await registry.CreateCompanyAsync(http.CompanyAccess(), http.UserId(), request.Data(), cancellationToken),
                view => Results.Json(view, statusCode: StatusCodes.Status201Created)))
            .RequirePermission(PermissionCatalog.RegistryCompaniesCreate);

        routes.MapPut("/companies/{id:guid}", async (
                Guid id, CompanyRequest request, RegistryService registry, HttpContext http,
                CancellationToken cancellationToken) =>
            Respond(
                await registry.EditCompanyAsync(
                    http.CompanyAccess(), http.UserId(), id, request.Data(), request.Version, cancellationToken),
                Results.Ok))
            .RequirePermission(PermissionCatalog.RegistryCompaniesEdit);

        routes.MapGet("/employees", async (
                RegistryService registry, HttpContext http, CancellationToken cancellationToken,
                Guid? companyId = null, int page = 1, int pageSize = 50) =>
            Respond(
                await registry.ListEmployeesAsync(
                    http.CompanyAccess(), companyId, page, pageSize, cancellationToken),
                Paged))
            .RequirePermission(PermissionCatalog.RegistryEmployeesView);

        routes.MapPost("/employees", async (
                EmployeeRequest request, RegistryService registry, HttpContext http,
                CancellationToken cancellationToken) =>
            Respond(
                await registry.CreateEmployeeAsync(
                    http.CompanyAccess(), http.UserId(), request.CompanyId, request.Data(), cancellationToken),
                view => Results.Json(view, statusCode: StatusCodes.Status201Created)))
            .RequirePermission(PermissionCatalog.RegistryEmployeesCreate);

        routes.MapPut("/employees/{id:guid}", async (
                Guid id, EmployeeRequest request, RegistryService registry, HttpContext http,
                CancellationToken cancellationToken) =>
            Respond(
                await registry.EditEmployeeAsync(
                    http.CompanyAccess(), http.UserId(), id, request.Data(), request.Version, cancellationToken),
                Results.Ok))
            .RequirePermission(PermissionCatalog.RegistryEmployeesEdit);

        routes.MapPut("/employees/{id:guid}/termination", async (
                Guid id, TerminationRequest request, RegistryService registry, HttpContext http,
                CancellationToken cancellationToken) =>
            Respond(
                await registry.ChangeTerminationAsync(
                    http.CompanyAccess(), http.UserId(), id, request.Data(), request.Version, cancellationToken),
                Results.Ok))
            .RequirePermission(PermissionCatalog.RegistryEmployeesEdit);

        routes.MapGet("/companies/{id:guid}/history", async (
                Guid id, RegistryService registry, HttpContext http, CancellationToken cancellationToken,
                int page = 1, int pageSize = 50) =>
            Respond(
                await registry.GetCompanyHistoryAsync(http.CompanyAccess(), id, page, pageSize, cancellationToken),
                Paged))
            // A trilha da empresa traz também os dados dos empregados.
            .RequirePermission(PermissionCatalog.RegistryHistoryView)
            .RequirePermission(PermissionCatalog.RegistryCompaniesView)
            .RequirePermission(PermissionCatalog.RegistryEmployeesView);

        routes.MapGet("/employees/{id:guid}/history", async (
                Guid id, RegistryService registry, HttpContext http, CancellationToken cancellationToken,
                int page = 1, int pageSize = 50) =>
            Respond(
                await registry.GetEmployeeHistoryAsync(http.CompanyAccess(), id, page, pageSize, cancellationToken),
                Paged))
            .RequirePermission(PermissionCatalog.RegistryHistoryView)
            .RequirePermission(PermissionCatalog.RegistryEmployeesView);

        routes.MapGet("/employees/{id:guid}/salary-history", async (
                Guid id, RegistryService registry, HttpContext http, CancellationToken cancellationToken) =>
            Respond(
                await registry.GetSalaryHistoryAsync(http.CompanyAccess(), id, cancellationToken), Results.Ok))
            .RequirePermission(PermissionCatalog.RegistryEmployeesView);

        routes.MapPost("/employees/{id:guid}/salary-changes", async (
                Guid id, SalaryChangeRequest request, RegistryService registry, HttpContext http,
                CancellationToken cancellationToken) =>
            Respond(
                await registry.ChangeSalaryAsync(
                    http.CompanyAccess(), http.UserId(), id, request.Data(), request.Version, cancellationToken),
                Results.Ok))
            .RequirePermission(PermissionCatalog.RegistryEmployeesEdit);

        routes.MapLeaves();
    }

    private static void MapLeaves(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/employees/{id:guid}/leaves", async (
                Guid id, RegistryService registry, HttpContext http, CancellationToken cancellationToken) =>
            Respond(await registry.ListLeavesAsync(http.CompanyAccess(), id, cancellationToken), Results.Ok))
            .RequirePermission(PermissionCatalog.RegistryEmployeesView);

        routes.MapPost("/employees/{id:guid}/leaves", async (
                Guid id, LeaveRequest request, RegistryService registry, HttpContext http,
                CancellationToken cancellationToken) =>
            Respond(
                await registry.RecordLeaveAsync(
                    http.CompanyAccess(), http.UserId(), id, request.Data(), request.Version, cancellationToken),
                view => Results.Json(view, statusCode: StatusCodes.Status201Created)))
            .RequirePermission(PermissionCatalog.RegistryEmployeesEdit);

        routes.MapPut("/employees/{id:guid}/leaves/{leaveId:guid}", async (
                Guid id, Guid leaveId, LeaveRequest request, RegistryService registry, HttpContext http,
                CancellationToken cancellationToken) =>
            Respond(
                await registry.ChangeLeaveAsync(
                    http.CompanyAccess(), http.UserId(), id, leaveId, request.Data(), request.Version,
                    cancellationToken),
                Results.Ok))
            .RequirePermission(PermissionCatalog.RegistryEmployeesEdit);

        routes.MapPost("/employees/{id:guid}/leaves/{leaveId:guid}/cancel", async (
                Guid id, Guid leaveId, LeaveCancellationRequest request, RegistryService registry, HttpContext http,
                CancellationToken cancellationToken) =>
            Respond(
                await registry.CancelLeaveAsync(
                    http.CompanyAccess(), http.UserId(), id, leaveId, request.Reason, request.Version,
                    cancellationToken),
                Results.Ok))
            .RequirePermission(PermissionCatalog.RegistryEmployeesEdit);
    }

    private static IResult Paged<T>(Page<T> page) =>
        Results.Ok(new { items = page.Items, total = page.Total, page = page.PageNumber, pageSize = page.PageSize });

    private static IResult Respond<T>(Result<T> result, Func<T, IResult> success)
    {
        if (result.IsSuccess)
        {
            return success(result.Value);
        }

        var error = result.Error;
        var status = error == RegistryErrors.CompanyNotFound || error == RegistryErrors.EmployeeNotFound
            || error.Code == "leave.not_found"
            ? StatusCodes.Status404NotFound
            : error == RegistryErrors.ScopeForbidden
                ? StatusCodes.Status403Forbidden
                : error == RegistryErrors.CnpjInUse || error == RegistryErrors.CpfInUse
                    || error == RegistryErrors.NameMismatch || error == RegistryErrors.EmployeeExists
                    || error == RegistryErrors.Conflict || error == RegistryErrors.Refused
                    || error.Code is "salary.admission_conflicts_with_history" or "employment.admission_after_termination"
                        or "employment.admission_conflicts_with_leave" or "employment.termination_conflicts_with_leave"
                        or "leave.overlap" or "leave.cancelled"
                        ? StatusCodes.Status409Conflict
                        : StatusCodes.Status400BadRequest;
        return Problems.Result(status, error);
    }
}
