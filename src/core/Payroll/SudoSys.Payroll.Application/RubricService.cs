using SudoSys.Payroll.Domain.Calculation;
using SudoSys.Payroll.Domain.Rubrics;
using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application;

public static class RubricErrors
{
    public static Error NotFound { get; } = new("payroll.rubric.not_found", "Rubric not found.");

    public static Error CodeExists { get; } = new("payroll.rubric.code_exists", "This code is already in use.");

    public static Error VersionConflict { get; } =
        new("payroll.rubric.version_conflict", "The rubric changed since it was read.");

    public static Error EffectiveFromInvalid { get; } =
        new("payroll.rubric.effective_from_invalid", "Say from which competence (MM/AAAA) this definition applies.");
}

public sealed record RubricVersionView(
    int Revision, string EffectiveFrom, string Name, RubricType Type, RubricInput Input, RubricClass Class,
    string? Nature, decimal Factor, string Formula, bool Inss, bool Irrf, bool Fgts, AverageBasis VacationAverage,
    Guid AuthorId, DateTimeOffset CreatedAt);

/// <summary><see cref="Current"/> é a versão que vale na competência pedida.</summary>
public sealed record RubricView(Guid Id, int Code, int LastRevision, RubricVersionView Current);

public sealed record RubricDetail(Guid Id, int Code, int LastRevision, IReadOnlyList<RubricVersionView> Versions);

public sealed record RubricSimulationRequest(
    string? Competence, string? PaymentMonth, decimal Salary, decimal? ContractSalary, int Dependents,
    decimal? MonthlyHours, decimal? MinimumWage, int? WorkingDays, int? RestDays,
    IReadOnlyList<RubricLaunch> Launches);

public sealed record SimulationLine(
    int Code, string Name, RubricType Type, decimal Reference, decimal Amount, string Formula,
    IReadOnlyDictionary<string, decimal> Inputs);

public sealed record RubricSimulation(
    decimal Salary, IReadOnlyList<SimulationLine> Lines, decimal Earnings, decimal Deductions, decimal InssBase,
    decimal Inss, decimal IrrfBase, decimal Irrf, decimal FgtsBase, decimal Fgts, decimal Net);

public sealed class RubricService(IRubricStore store, ILegalTableStore legalTables, TimeProvider time)
{
    private const decimal MaxAmount = 999_999_999.99m;

    /// <summary>Sem competência, a última definição de cada rubrica.</summary>
    public async Task<Result<IReadOnlyList<RubricView>>> ListAsync(
        string? competence, CancellationToken cancellationToken)
    {
        Competencia? month = null;
        if (competence is not null)
        {
            var parsed = Competencia.Parse(competence);
            if (parsed.IsFailure)
            {
                return Result.Failure<IReadOnlyList<RubricView>>(parsed.Error);
            }

            month = parsed.Value;
        }

        var stored = await store.LoadAsync(cancellationToken);
        IReadOnlyList<RubricView> views =
        [
            .. stored.OrderBy(item => item.Rubric.Code)
                .Select(item => (item, Current: RubricVersion.InForce(
                    item.Versions, month ?? item.Versions.Max(version => version.EffectiveFrom)!)))
                .Where(pair => pair.Current is not null)
                .Select(pair => new RubricView(
                    pair.item.Rubric.Id, pair.item.Rubric.Code, Last(pair.item), View(pair.Current!))),
        ];
        return Result.Success(views);
    }

    public async Task<Result<RubricDetail>> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = (await store.LoadAsync(cancellationToken)).SingleOrDefault(r => r.Rubric.Id == id);
        return item is null
            ? Result.Failure<RubricDetail>(RubricErrors.NotFound)
            : Result.Success(Detail(item));
    }

    public Task<Result<RubricDetail>> CreateAsync(
        int code, string? effectiveFrom, RubricData data, Guid authorId, CancellationToken cancellationToken) =>
        store.ChangeAsync(
            async () =>
            {
                var stored = await store.LoadAsync(cancellationToken);
                if (stored.Any(item => item.Rubric.Code == code))
                {
                    return Result.Failure<RubricDetail>(RubricErrors.CodeExists);
                }

                var rubric = Rubric.Create(store.OfficeId, code);
                if (rubric.IsFailure)
                {
                    return Result.Failure<RubricDetail>(rubric.Error);
                }

                var version = Prepare(stored, rubric.Value, 1, effectiveFrom, data, authorId);
                if (version.IsFailure)
                {
                    return Result.Failure<RubricDetail>(version.Error);
                }

                store.Add(rubric.Value);
                store.Add(version.Value);
                return Result.Success(Detail(new StoredRubric(rubric.Value, [version.Value])));
            },
            cancellationToken);

    /// <summary><paramref name="revision"/> é a última que quem grava leu.</summary>
    public Task<Result<RubricDetail>> AddVersionAsync(
        Guid id, int revision, string? effectiveFrom, RubricData data, Guid authorId,
        CancellationToken cancellationToken) =>
        store.ChangeAsync(
            async () =>
            {
                var stored = await store.LoadAsync(cancellationToken);
                var item = stored.SingleOrDefault(r => r.Rubric.Id == id);
                if (item is null)
                {
                    return Result.Failure<RubricDetail>(RubricErrors.NotFound);
                }

                if (Last(item) != revision)
                {
                    return Result.Failure<RubricDetail>(RubricErrors.VersionConflict);
                }

                var version = Prepare(stored, item.Rubric, revision + 1, effectiveFrom, data, authorId);
                if (version.IsFailure)
                {
                    return Result.Failure<RubricDetail>(version.Error);
                }

                store.Add(version.Value);
                return Result.Success(Detail(item with { Versions = [.. item.Versions, version.Value] }));
            },
            cancellationToken);

    /// <summary>Calcula um empregado hipotético com as rubricas vigentes, sem gravar nada.</summary>
    public async Task<Result<RubricSimulation>> SimulateAsync(
        RubricSimulationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var competence = Competencia.Parse(request.Competence);
        if (competence.IsFailure)
        {
            return Result.Failure<RubricSimulation>(competence.Error);
        }

        var payment = Competencia.Parse(request.PaymentMonth);
        if (payment.IsFailure)
        {
            return Result.Failure<RubricSimulation>(PayslipErrors.PaymentMonthInvalid);
        }

        var contract = request.ContractSalary ?? request.Salary;
        if (!IsAmount(request.Salary) || !IsAmount(contract)
            || request.MinimumWage is { } wage && !IsAmount(wage)
            || request.Dependents is < 0 or > PayslipPreviewService.MaxDependents
            || request.MonthlyHours is <= 0 or > 744
            || request.WorkingDays is < 0 or > 31 || request.RestDays is < 0 or > 31
            || request.Launches.Count > 100
            || request.Launches.Any(l => l.Reference > MaxAmount || l.Value > MaxAmount))
        {
            return Result.Failure<RubricSimulation>(
                new Error("payroll.rubric.simulation_invalid", "Check the values informed for the simulation."));
        }

        var stored = await store.LoadAsync(cancellationToken);
        var catalog = Catalog(stored, competence.Value);
        if (catalog.IsFailure)
        {
            return Result.Failure<RubricSimulation>(catalog.Error);
        }

        var legal = await legalTables.LoadAsync(cancellationToken);
        var context = new RubricContext(
            new Money(request.Salary), new Money(contract), request.Dependents,
            DateTime.DaysInMonth(competence.Value.Year, competence.Value.Month), request.MonthlyHours,
            request.MinimumWage is { } minimum ? new Money(minimum) : null, request.WorkingDays, request.RestDays);
        var taxes = new TableTaxRules(
            competence.Value, payment.Value, request.Dependents, legal.Tables, RoundingPolicy.Provisional);
        var result = RubricEngine.Calculate(
            context, catalog.Value, request.Launches, taxes, RoundingPolicy.Provisional);
        if (result.IsFailure)
        {
            return Result.Failure<RubricSimulation>(result.Error);
        }

        var value = result.Value;
        return Result.Success(new RubricSimulation(
            request.Salary,
            [
                .. value.Lines.Select(line => new SimulationLine(
                    line.Code, line.Rubric.Name, line.Rubric.Type, line.Reference, line.Amount.Amount, line.Formula,
                    line.Inputs)),
            ],
            value.Earnings.Amount, value.Deductions.Amount, value.InssBase.Amount, value.Inss.Amount,
            value.IrrfBase.Amount, value.Irrf.Amount, value.FgtsBase.Amount, value.Fgts.Amount, value.Net.Amount));
    }

    // Valida a definição e o catálogo que resulta dela, na vigência nova e em cada mudança posterior.
    private Result<RubricVersion> Prepare(
        IReadOnlyList<StoredRubric> stored, Rubric rubric, int revision, string? effectiveFrom, RubricData data,
        Guid authorId)
    {
        var month = Competencia.Parse(effectiveFrom);
        if (month.IsFailure)
        {
            return Result.Failure<RubricVersion>(RubricErrors.EffectiveFromInvalid);
        }

        var definition = Rubric.Define(data);
        if (definition.IsFailure)
        {
            return Result.Failure<RubricVersion>(definition.Error);
        }

        var version = RubricVersion.Create(
            rubric, revision, month.Value, definition.Value, authorId, time.GetUtcNow());
        var current = stored.SingleOrDefault(item => item.Rubric.Id == rubric.Id);
        var proposed = stored.Where(item => item.Rubric.Id != rubric.Id)
            .Append(new StoredRubric(rubric, [.. current?.Versions ?? [], version]))
            .ToList();

        var boundaries = proposed.SelectMany(item => item.Versions).Select(v => v.EffectiveFrom)
            .Where(boundary => boundary >= month.Value).Distinct().Order();
        foreach (var boundary in boundaries)
        {
            var catalog = Catalog(proposed, boundary);
            var valid = catalog.IsFailure ? Result.Failure(catalog.Error) : RubricCatalog.Validate(catalog.Value);
            if (valid.IsFailure)
            {
                return Result.Failure<RubricVersion>(
                    new Error(valid.Error.Code, $"From {boundary}: {valid.Error.Message}"));
            }
        }

        return Result.Success(version);
    }

    private static Result<Dictionary<int, RubricDefinition>> Catalog(
        IReadOnlyList<StoredRubric> stored, Competencia competence)
    {
        var catalog = new Dictionary<int, RubricDefinition>();
        foreach (var item in stored)
        {
            if (RubricVersion.InForce(item.Versions, competence) is not { } version)
            {
                continue;
            }

            var definition = version.Definition();
            if (definition.IsFailure)
            {
                return Result.Failure<Dictionary<int, RubricDefinition>>(definition.Error);
            }

            catalog.Add(item.Rubric.Code, definition.Value);
        }

        return Result.Success(catalog);
    }

    private static bool IsAmount(decimal amount) =>
        amount >= 0 && amount <= MaxAmount && decimal.Round(amount, 2) == amount;

    private static int Last(StoredRubric item) => item.Versions.Max(version => version.Revision);

    private static RubricDetail Detail(StoredRubric item) => new(
        item.Rubric.Id, item.Rubric.Code, Last(item),
        [.. item.Versions.OrderByDescending(v => v.EffectiveFrom).ThenByDescending(v => v.Revision).Select(View)]);

    private static RubricVersionView View(RubricVersion v) => new(
        v.Revision, v.EffectiveFrom.ToString(), v.Name, v.Type, v.Input, v.Class, v.Nature, v.Factor, v.FormulaText,
        v.Inss, v.Irrf, v.Fgts, v.VacationAverage, v.AuthorId, v.CreatedAtUtc);

    private sealed class TableTaxRules(
        Competencia competence, Competencia paymentMonth, int dependents, PayrollTables tables,
        RoundingPolicy rounding) : ITaxRules
    {
        public Result<Money> Inss(Money incomeBase) =>
            Total(InssCalculator.Calculate(competence, incomeBase, tables.Inss, rounding));

        public Result<Money> Irrf(Money taxableIncome, Money inss)
        {
            var result = IrrfCalculator.FromSeparateBases(
                paymentMonth, taxableIncome, inss, dependents, tables.Irrf, rounding);
            return result.IsSuccess
                ? Result.Success(result.Value.Total)
                : Result.Failure<Money>(result.Error);
        }

        public Result<Money> Fgts(Money incomeBase) =>
            Total(FgtsCalculator.Calculate(competence, incomeBase, tables.Fgts, rounding));

        private static Result<Money> Total(Result<TaxResult> result) => result.IsSuccess
            ? Result.Success(result.Value.Total)
            : Result.Failure<Money>(result.Error);
    }
}
