using SudoSys.Api.Security;
using SudoSys.Identity.Domain;
using SudoSys.Payroll.Application;
using SudoSys.Payroll.Domain.Rubrics;
using SudoSys.SharedKernel;

namespace SudoSys.Api.Endpoints;

/// <summary>Enumerações viajam como texto (<c>earning</c>, <c>hours</c>…).</summary>
public sealed class RubricBody
{
    public int Code { get; init; }

    public string? EffectiveFrom { get; init; }

    /// <summary>Última revisão lida; só na nova versão.</summary>
    public int Revision { get; init; }

    public string? Name { get; init; }

    public string? Type { get; init; }

    public string? Input { get; init; }

    public string? Class { get; init; }

    public string? Nature { get; init; }

    public decimal? Factor { get; init; }

    public string? Formula { get; init; }

    public bool? Inss { get; init; }

    public bool? Irrf { get; init; }

    public bool? Fgts { get; init; }

    public string? VacationAverage { get; init; }

    internal RubricData Data() => new(
        Name, Parse<RubricType>(Type), Parse<RubricInput>(Input), Parse<RubricClass>(Class), Nature, Factor,
        Formula, Inss, Irrf, Fgts, Parse<AverageBasis>(VacationAverage));

    // Número não é aceito: só o nome.
    private static T? Parse<T>(string? text)
        where T : struct, Enum =>
        text is { Length: > 0 } && char.IsAsciiLetter(text[0]) && Enum.TryParse<T>(text, ignoreCase: true, out var value)
            ? value
            : null;
}

public sealed class SimulationLaunchBody
{
    public int Code { get; init; }

    public decimal Reference { get; init; }

    public decimal Value { get; init; }
}

public sealed class SimulationBody
{
    public string? Competence { get; init; }

    public string? PaymentMonth { get; init; }

    public decimal Salary { get; init; }

    public decimal? ContractSalary { get; init; }

    public int Dependents { get; init; }

    public decimal? MonthlyHours { get; init; }

    public decimal? MinimumWage { get; init; }

    public int? WorkingDays { get; init; }

    public int? RestDays { get; init; }

    public List<SimulationLaunchBody?>? Launches { get; init; }

    internal RubricSimulationRequest Request() => new(
        Competence, PaymentMonth, Salary, ContractSalary, Dependents, MonthlyHours, MinimumWage, WorkingDays,
        RestDays, [.. (Launches ?? []).OfType<SimulationLaunchBody>()
            .Select(launch => new RubricLaunch(launch.Code, launch.Reference, launch.Value))]);
}

public static class RubricEndpoints
{
    public static void MapRubrics(this IEndpointRouteBuilder routes)
    {
        var rubrics = routes.MapGroup("/payroll/rubrics");

        rubrics.MapGet("", async (RubricService service, CancellationToken cancellationToken, string? competence) =>
            {
                var result = await service.ListAsync(competence, cancellationToken);
                return result.IsFailure
                    ? Failure(result.Error)
                    : Results.Ok(new { items = result.Value.Select(Summary) });
            })
            .RequirePermission(PermissionCatalog.PayrollRubricsView);

        rubrics.MapGet("/variables", () => Results.Ok(new
            {
                items = Variables.All.Select(pair => new { name = pair.Key, description = pair.Value }),
            }))
            .RequirePermission(PermissionCatalog.PayrollRubricsView);

        rubrics.MapGet("/{id:guid}", async (Guid id, RubricService service, CancellationToken cancellationToken) =>
            {
                var result = await service.FindAsync(id, cancellationToken);
                return result.IsFailure ? Failure(result.Error) : Results.Ok(Detail(result.Value));
            })
            .RequirePermission(PermissionCatalog.PayrollRubricsView);

        rubrics.MapPost("", async (
                RubricBody body, RubricService service, HttpContext http, CancellationToken cancellationToken) =>
            {
                var result = await service.CreateAsync(
                    body.Code, body.EffectiveFrom, body.Data(), http.UserId(), cancellationToken);
                return result.IsFailure
                    ? Failure(result.Error)
                    : Results.Created($"/payroll/rubrics/{result.Value.Id}", Detail(result.Value));
            })
            .RequirePermission(PermissionCatalog.PayrollRubricsManage);

        rubrics.MapPost("/{id:guid}/versions", async (
                Guid id, RubricBody body, RubricService service, HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var result = await service.AddVersionAsync(
                    id, body.Revision, body.EffectiveFrom, body.Data(), http.UserId(), cancellationToken);
                return result.IsFailure ? Failure(result.Error) : Results.Ok(Detail(result.Value));
            })
            .RequirePermission(PermissionCatalog.PayrollRubricsManage);

        // POST porque leva um corpo; não grava nada.
        rubrics.MapPost("/simulate", async (
                SimulationBody body, RubricService service, CancellationToken cancellationToken) =>
            {
                var result = await service.SimulateAsync(body.Request(), cancellationToken);
                return result.IsFailure
                    ? Failure(result.Error)
                    : Results.Ok(new
                    {
                        result.Value.Salary,
                        lines = result.Value.Lines.Select(line => new
                        {
                            line.Code, line.Name, type = Name(line.Type), line.Reference, line.Amount, line.Formula,
                            inputs = line.Inputs.Select(input => new { name = input.Key, value = input.Value }),
                        }),
                        result.Value.Earnings,
                        result.Value.Deductions,
                        result.Value.InssBase,
                        result.Value.Inss,
                        result.Value.IrrfBase,
                        result.Value.Irrf,
                        result.Value.FgtsBase,
                        result.Value.Fgts,
                        result.Value.Net,
                    });
            })
            .RequirePermission(PermissionCatalog.PayrollRubricsView);
    }

    private static string Name<T>(T value)
        where T : struct, Enum =>
        System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    private static object Version(RubricVersionView v) => new
    {
        v.Revision, v.EffectiveFrom, v.Name, type = Name(v.Type), input = Name(v.Input), @class = Name(v.Class),
        v.Nature, v.Factor, v.Formula, v.Inss, v.Irrf, v.Fgts, vacationAverage = Name(v.VacationAverage),
        v.AuthorId, v.CreatedAt,
    };

    private static object Summary(RubricView rubric) => new
    {
        rubric.Id, rubric.Code, rubric.LastRevision, current = Version(rubric.Current),
    };

    private static object Detail(RubricDetail rubric) => new
    {
        rubric.Id, rubric.Code, rubric.LastRevision, versions = rubric.Versions.Select(Version),
    };

    // A mensagem da fórmula diz onde está o erro: vai junto no detalhe.
    private static IResult Failure(Error error) => Problems.Result(
        error.Code switch
        {
            "payroll.rubric.not_found" => StatusCodes.Status404NotFound,
            "payroll.rubric.code_exists" or "payroll.rubric.version_conflict" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        },
        error);
}
