using SudoSys.Api.Adapters;
using SudoSys.Api.Security;
using SudoSys.Identity.Domain;
using SudoSys.Registry.Application;

namespace SudoSys.Api.Endpoints;

/// <summary>
/// Importação de empregados por CSV ou XML de admissão do eSocial: prévia e confirmação recebem o mesmo arquivo no corpo, que não é
/// guardado.
/// </summary>
public static partial class EmployeeImportEndpoints
{
    public static void MapEmployeeImport(this IEndpointRouteBuilder routes)
    {
        // Só o cabeçalho, sem dado nenhum: o navegador baixa por um link comum.
        routes.MapGet("/employees/import-template", () =>
                Results.File(EmployeeCsv.Template(), "text/csv; charset=utf-8", EmployeeCsv.TemplateName))
            .AllowAnonymous();

        foreach (var (path, commit) in new[] { ("employee-imports/preview", false), ("employee-imports", true) })
        {
            routes.MapPost($"/companies/{{id:guid}}/{path}", (
                    Guid id, Upload upload, RegistryService registry, HttpContext http,
                    ILogger<ImportedEmployee> logger, CancellationToken cancellationToken) =>
                    ImportAsync(id, commit, upload, registry, http, logger, cancellationToken))
                .RequirePermission(PermissionCatalog.RegistryEmployeesCreate)
                .RequireRateLimiting(RateLimits.Import)
                // Acima do limite do arquivo, para a recusa ter o código certo.
                .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(4 * EmployeeCsv.MaxBytes));
        }
    }

    private static async Task<IResult> ImportAsync(
        Guid companyId, bool commit, Upload upload, RegistryService registry, HttpContext http, ILogger logger,
        CancellationToken cancellationToken)
    {
        EmployeeCsvFile file;
        if (EsocialAdmissionXml.Looks(upload.Bytes))
        {
            var company = await registry.GetCompanyAsync(http.CompanyAccess(), companyId, cancellationToken);
            if (company.IsFailure)
            {
                return Problems.Result(StatusCodes.Status404NotFound, company.Error);
            }

            file = EsocialAdmissionXml.Read(upload.Bytes, company.Value.Cnpj);
        }
        else
        {
            file = EmployeeCsv.Read(upload.Bytes);
        }

        if (file.Error is { } refusal)
        {
            return Problems.Result(StatusCodes.Status400BadRequest, refusal.Code);
        }

        var readable = file.Rows.Where(row => row.Errors.Count == 0).ToList();
        var result = await registry.ImportEmployeesAsync(
            http.CompanyAccess(), http.UserId(), companyId,
            [.. readable.Select(row => new ImportedEmployee(row.Line, new EmployeeData(
                row.Name, row.FullCpf, row.AdmissionDate!.Value, row.BaseSalary!.Value, row.JobTitle)))],
            commit && readable.Count == file.Rows.Count, cancellationToken);
        if (result.IsFailure)
        {
            var status = result.Error == RegistryErrors.CompanyNotFound
                ? StatusCodes.Status404NotFound
                : StatusCodes.Status409Conflict;
            return Problems.Result(status, result.Error);
        }

        var refused = result.Value.Errors.ToDictionary(
            item => item.Line, item => new ImportError(EmployeeCsv.ColumnOf(item.Error.Code), item.Error.Code));
        var rows = file.Rows.Select(row => new
        {
            row.Line,
            row.Name,
            row.Cpf,
            completedCpf = row.FullCpf == row.Cpf ? null : row.FullCpf,
            row.Admission,
            row.Salary,
            row.JobTitle,
            errors = refused.TryGetValue(row.Line, out var error) ? [.. row.Errors, error] : row.Errors
        }).ToList();
        var invalid = rows.Count(row => row.errors.Count > 0);
        // A prévia responde se um CPF já existe: cada uso fica registrado, só com contagens.
        LogImport(logger, commit, http.UserId(), companyId, rows.Count, invalid, result.Value.Imported);
        return Results.Ok(new { rows, invalid, imported = result.Value.Imported });
    }

    [LoggerMessage(LogLevel.Information,
        "Employee import (commit: {Commit}) by user {UserId} in company {CompanyId}: {Rows} rows, "
        + "{Invalid} refused, {Imported} imported.")]
    private static partial void LogImport(
        ILogger logger, bool commit, Guid userId, Guid companyId, int rows, int invalid, int imported);

    /// <summary>
    /// O arquivo, lido como parâmetro: assim o acesso é conferido de novo só depois de o corpo chegar, como
    /// nas rotas com JSON.
    /// </summary>
    internal sealed record Upload(byte[] Bytes)
    {
        // Lê no máximo um byte além do limite: o resto não interessa para recusar.
        public static async ValueTask<Upload?> BindAsync(HttpContext http)
        {
            var buffer = new byte[EmployeeCsv.MaxBytes + 1];
            try
            {
                var length = await http.Request.Body.ReadAtLeastAsync(
                    buffer, buffer.Length, throwOnEndOfStream: false, http.RequestAborted);
                return new Upload(buffer[..length]);
            }
            // Acima do limite do servidor, ele recusa a leitura: vale o mesmo aviso de arquivo grande.
            catch (BadHttpRequestException exception)
                when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                return new Upload(buffer);
            }
        }
    }
}
