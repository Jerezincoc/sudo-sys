using SudoSys.Payroll.Domain.Runs;
using SudoSys.Payroll.Domain.Tests;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application.Tests;

public class PayrollCalculationServiceTests
{
    private static readonly CompanyId Company = CompanyId.New();
    private static readonly Guid Employee = Guid.NewGuid();

    private readonly PayrollRunServiceTests.FakeStore _runs = new();
    private readonly FakeCalculations _calculations = new();
    private readonly PayrollCalculationService _service;
    private decimal _salary = 3000m;
    private DateOnly? _termination;

    public PayrollCalculationServiceTests() =>
        _service = new PayrollCalculationService(_runs, _calculations, new Legal(), TimeProvider.System);

    [Fact]
    public async Task LeOsVinculosSoDepoisDeObterOLock()
    {
        var run = await RunAsync();
        // Outro pedido muda o salário enquanto este ainda não tem o lock.
        _calculations.Locking = () => _salary = 7000m;

        var calculated = await CalculateAsync(run);

        Assert.True(calculated.IsSuccess);
        Assert.Equal(7000m, Assert.Single(_calculations.Results).Data.Salary.Amount);
        Assert.Equal(["lock", "load", "start", "complete"], _calculations.Events);
    }

    [Fact]
    public async Task ComOLockOcupadoNemLeOsVinculos()
    {
        var run = await RunAsync();
        _calculations.Busy = true;

        var calculated = await CalculateAsync(run);

        Assert.Equal("payroll.calculation.in_progress", calculated.Error.Code);
        Assert.Equal(["lock"], _calculations.Events);
    }

    [Fact]
    public async Task SelecaoForaDaFolhaOuLeituraRecusadaNaoAbreJob()
    {
        var run = await RunAsync();

        var outside = await CalculateAsync(run, [Guid.NewGuid()]);
        var refused = await _service.CalculateAsync(
            RunScope.All, run, () => Task.FromResult(Result.Failure<IReadOnlyList<CalculationSubject>>(
                RunErrors.CompanyNotFound)), null, "chave", Guid.NewGuid());

        Assert.Equal("payroll.employment_not_in_run", outside.Error.Code);
        Assert.Equal("company.not_found", refused.Error.Code);
        Assert.DoesNotContain("start", _calculations.Events);
    }

    [Fact]
    public async Task DesligadoAntesDaCompetenciaNaoECalculado()
    {
        var run = await RunAsync();
        _termination = new DateOnly(2026, 1, 31);

        var absent = await CalculateAsync(run, [Employee]);
        _runs.Calculated.Add((run, Employee));
        var kept = await _service.CalculateAsync(RunScope.All, run, LoadAsync, null, "outra", Guid.NewGuid());

        Assert.Equal("payroll.employment_not_in_run", absent.Error.Code);
        Assert.Equal((0, 1), (kept.Value.Counts.Calculated, kept.Value.Counts.Blocked));
    }

    [Fact]
    public async Task NoMesDaSaidaNadaECalculadoNemSomadoEContaComoRescisao()
    {
        var run = await RunAsync();
        await CalculateAsync(run);
        _termination = new DateOnly(2026, 2, 10);

        var again = await _service.CalculateAsync(RunScope.All, run, LoadAsync, [Employee], "outra", Guid.NewGuid());
        var sheet = await _service.SheetAsync(run, (await LoadAsync()).Value, default);

        Assert.Equal(new JobCounts(0, 0, 0, 0), again.Value.Counts);
        var line = sheet.Lines[Employee];
        Assert.Equal((LineSituation.Termination, null, null, false), (line.Situation, line.CalculationId, line.Totals, line.Checked));
        Assert.Equal(new SheetCounts(1, 0, 0, 0, 0, 0, 0, 1), sheet.Counts);
        Assert.Equal(Money.Zero, sheet.Totals.Net);
    }

    private async Task<Guid> RunAsync() => (await new PayrollRunService(_runs, new Legal(), TimeProvider.System)
        .CreateAsync(RunScope.All, Company, "02/2026", "02/2026", default)).Value.Id;

    private Task<Result<CalculationSummary>> CalculateAsync(Guid run, IReadOnlyList<Guid>? selection = null) =>
        _service.CalculateAsync(RunScope.All, run, LoadAsync, selection, "chave", Guid.NewGuid());

    private Task<Result<IReadOnlyList<CalculationSubject>>> LoadAsync()
    {
        _calculations.Events.Add("load");
        return Task.FromResult(Result.Success<IReadOnlyList<CalculationSubject>>(
            [new(Employee, Company, new DateOnly(2025, 1, 1), new Money(_salary), "52998224725", _termination)]));
    }

    private sealed class Legal : ILegalTableStore
    {
        public Task<LegalTables> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new LegalTables(OfficialTables.All, []));
    }

    private sealed class FakeCalculations : ICalculationStore
    {
        public List<string> Events { get; } = [];

        public List<(Guid EmploymentId, CalculationData Data)> Results { get; } = [];

        public bool Busy { get; set; }

        public Action? Locking { get; set; }

        public Task<ICalculationLock?> TryLockAsync(PayrollRun run)
        {
            Events.Add("lock");
            Locking?.Invoke();
            return Task.FromResult<ICalculationLock?>(Busy ? null : new Lock(this));
        }

        public Task<IReadOnlyDictionary<Guid, StoredCalculation>> CurrentAsync(
            Guid runId, IReadOnlyCollection<Guid> employmentIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, StoredCalculation>>(new Dictionary<Guid, StoredCalculation>());

        public Task<CalculationDetail?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<CalculationDetail?>(null);

        public Task<IReadOnlyDictionary<Guid, CalculationDetail>> FindManyAsync(
            IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, CalculationDetail>>(new Dictionary<Guid, CalculationDetail>());

        public Task AddCheckAsync(Guid calculationId, CheckMark mark, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class Lock(FakeCalculations store) : ICalculationLock
    {
        public Task<JobStart> StartAsync(JobRequest request)
        {
            store.Events.Add("start");
            return Task.FromResult(new JobStart(JobStartOutcome.Started, Guid.NewGuid()));
        }

        public Task CompleteAsync(
            Guid jobId, IReadOnlyList<(Guid EmploymentId, CalculationData Data)> results, JobCounts counts,
            Guid userId, DateTimeOffset now)
        {
            store.Events.Add("complete");
            store.Results.AddRange(results);
            return Task.CompletedTask;
        }

        public Task FailAsync(Guid jobId, string errorCode, DateTimeOffset now) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
