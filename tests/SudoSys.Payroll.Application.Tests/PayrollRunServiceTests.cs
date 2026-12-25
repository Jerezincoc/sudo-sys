using SudoSys.Payroll.Domain.Runs;
using SudoSys.Payroll.Domain.Tests;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application.Tests;

public class PayrollRunServiceTests
{
    private static readonly CompanyId Company = CompanyId.New();
    private static readonly Guid Author = Guid.NewGuid();

    private readonly FakeStore _store = new();
    private readonly PayrollRunService _service;

    public PayrollRunServiceTests() => _service = new PayrollRunService(_store, new Legal(), TimeProvider.System);

    [Fact]
    public async Task CriaUmaFolhaPorEmpresaECompetencia()
    {
        var run = await CreateAsync("02/2026", "03/2026");
        var again = await _service.CreateAsync(RunScope.All, Company, "02/2026", "02/2026", default);

        Assert.Equal(("02/2026", "03/2026", "monthly", "open"),
            (run.Competence, run.PaymentMonth, run.Kind, run.State));
        Assert.Empty(run.Warnings);
        Assert.Equal("payroll.run.already_exists", again.Error.Code);
    }

    [Fact]
    public async Task AvisaPagamentoAnteriorACompetencia()
    {
        var run = await CreateAsync("02/2026", "01/2026");

        Assert.Equal(["payroll.payment_before_competence"], run.Warnings);
    }

    [Theory]
    [InlineData("2/2026", "02/2026", "competencia.invalid")]
    [InlineData("02/2026", null, "payroll.payment_month_invalid")]
    public async Task RecusaMesMalFormado(string competence, string? paymentMonth, string code)
    {
        var run = await _service.CreateAsync(RunScope.All, Company, competence, paymentMonth, default);

        Assert.Equal(code, run.Error.Code);
    }

    [Fact]
    public async Task RecusaMesDePagamentoSemTabelaDeIrrfSemPrenderACompetencia()
    {
        var refused = await _service.CreateAsync(RunScope.All, Company, "03/2026", "03/2025", default);
        var run = await CreateAsync("03/2026", "03/2026");

        Assert.Equal("payroll.irrf_table_not_found", refused.Error.Code);
        Assert.Equal("03/2026", run.PaymentMonth);
    }

    internal sealed class Legal : ILegalTableStore
    {
        public Task<LegalTables> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new LegalTables(OfficialTables.All, []));
    }

    [Fact]
    public async Task EmpresaForaDoEscopoNaoExiste()
    {
        var run = await CreateAsync("02/2026", "02/2026");
        var other = new RunScope(new HashSet<CompanyId> { CompanyId.New() });

        Assert.Equal("company.not_found",
            (await _service.CreateAsync(other, Company, "03/2026", "03/2026", default)).Error.Code);
        Assert.Equal("company.not_found", (await _service.ListAsync(other, Company.Value, 1, 50, default)).Error.Code);
        Assert.Equal("payroll.run.not_found", (await _service.FindAsync(other, run.Id, default)).Error.Code);
        Assert.Equal("payroll.run.not_found", (await SaveAsync(run.Id, Employee(), Data(), null, other)).Error.Code);
    }

    [Fact]
    public async Task PrimeiraVezDependentesZeroComAlerta()
    {
        var run = await CreateAsync("02/2026", "02/2026");

        var line = Assert.Single(await LinesAsync(run, Employee()));

        Assert.Equal((0, null), (line.Content.Dependents, line.Version));
        Assert.Equal(["payroll.movement.dependents_not_informed"], line.Warnings);
        Assert.Empty(line.Impediments);
    }

    [Fact]
    public async Task CopiaDependentesDoMesAnteriorSemCopiarOResto()
    {
        var employee = Employee();
        var january = await CreateAsync("01/2026", "01/2026");
        await SaveAsync(january.Id, employee,
            Data() with { Dependents = 3, Entries = [new("Bônus", EntryType.Earning, 10m, true, true, true)] }, null);
        var february = await CreateAsync("02/2026", "02/2026");

        var line = Assert.Single(await LinesAsync(february, employee));

        Assert.Equal(3, line.Content.Dependents);
        Assert.Empty(line.Content.Entries);
        Assert.Empty(line.Warnings);
        Assert.Null(line.Version);
    }

    [Theory]
    [InlineData("2026-02-02", true)]
    [InlineData("2026-02-01", false)]
    [InlineData("2026-01-15", false)]
    public async Task AdmissaoNoMeioDoMesSemSalarioInformadoImpede(string admission, bool blocked)
    {
        var run = await CreateAsync("02/2026", "02/2026");

        var line = Assert.Single(await LinesAsync(run, Employee(admission)));

        Assert.Equal(blocked, line.Impediments.Contains("payroll.movement.month_salary_required"));
    }

    [Fact]
    public async Task SalarioInformadoOuForaDaFolhaLiberaOImpedimento()
    {
        var run = await CreateAsync("02/2026", "02/2026");
        var first = Employee("2026-02-10");
        var second = Employee("2026-02-10");

        var informed = await SaveAsync(
            run.Id, first, Data() with { MonthSalary = 500m, MonthSalaryReason = "19 dias" }, null);
        var off = await SaveAsync(run.Id, second, Data() with { OffPayroll = true, OffPayrollReason = "x" }, null);

        Assert.Empty(informed.Value.Impediments);
        Assert.Empty(off.Value.Impediments);
    }

    [Fact]
    public async Task GravaComVersaoERecusaLeituraVelha()
    {
        var run = await CreateAsync("02/2026", "02/2026");
        var employee = Employee();

        var created = (await SaveAsync(run.Id, employee, Data(), null)).Value;
        var twice = await SaveAsync(run.Id, employee, Data() with { Dependents = 1 }, null);
        var changed = (await SaveAsync(run.Id, employee, Data() with { Dependents = 1 }, created.Version)).Value;
        var stale = await SaveAsync(run.Id, employee, Data(), created.Version);

        Assert.NotNull(created.Version);
        Assert.NotEqual(created.Version, changed.Version);
        Assert.Equal("payroll.movement.version_conflict", twice.Error.Code);
        Assert.Equal("payroll.movement.version_conflict", stale.Error.Code);
        Assert.Equal(2, _store.Changes.Count);
        Assert.All(_store.Changes, change => Assert.Equal(Author, change.AuthorId));
    }

    [Fact]
    public async Task VinculoDeOutraEmpresaOuAdmitidoDepoisNaoEntra()
    {
        var run = await CreateAsync("02/2026", "02/2026");

        var later = await SaveAsync(run.Id, Employee("2026-03-01"), Data(), null);
        var other = await SaveAsync(run.Id, Employee() with { CompanyId = CompanyId.New() }, Data(), null);

        Assert.Equal("payroll.employment_not_in_run", later.Error.Code);
        Assert.Equal("payroll.employment_not_in_run", other.Error.Code);
    }

    [Theory]
    [InlineData("2026-02-01", false)]
    [InlineData("2026-02-14", false)]
    [InlineData("2026-02-28", false)]
    [InlineData("2026-03-01", true)]
    public async Task DesligadoAteOFimDaCompetenciaNaoEntraNaFolha(string termination, bool member)
    {
        var run = await CreateAsync("02/2026", "02/2026");
        var employee = Left(termination);

        var members = await _service.MembersAsync(run.Id, [employee], default);
        var saved = await SaveAsync(run.Id, employee, Data(), null);

        Assert.Equal(member, members.Contains(employee.Id));
        Assert.Equal(member ? null : "payroll.employment_not_in_run", saved.IsSuccess ? null : saved.Error.Code);
    }

    [Fact]
    public async Task SaidaNoMesComRegistroFicaImpedidaMesmoComSalarioDoMes()
    {
        var run = await CreateAsync("02/2026", "02/2026");
        var employee = Employee("2026-02-10");
        var data = Data() with { MonthSalary = 1500m, MonthSalaryReason = "Meio mês" };
        var saved = (await SaveAsync(run.Id, employee, data, null)).Value;
        var left = employee with { TerminationDate = new DateOnly(2026, 2, 28) };

        var line = Assert.Single(await LinesAsync(run, left));
        var refused = await SaveAsync(run.Id, left, data with { Dependents = 1 }, saved.Version);

        Assert.Equal(["payroll.employment_terminated"], line.Impediments);
        Assert.Equal("payroll.employment_terminated", refused.Error.Code);
        Assert.Single(_store.Changes);
    }

    [Fact]
    public async Task DesligadoAntesDaCompetenciaSaiDaFolhaSalvoSeJaTiverRegistro()
    {
        var run = await CreateAsync("02/2026", "02/2026");
        var clean = Left("2026-01-31");
        var moved = Employee();
        var off = Employee();
        var calculated = Employee();
        await SaveAsync(run.Id, moved, Data(), null);
        var saved = (await SaveAsync(run.Id, off, Data() with { OffPayroll = true, OffPayrollReason = "x" }, null)).Value;
        _store.Calculated.Add((run.Id, calculated.Id));
        var left = new DateOnly(2026, 1, 15);
        EmploymentFacts[] all =
        [
            clean, moved with { TerminationDate = left }, off with { TerminationDate = left },
            calculated with { TerminationDate = left }, Left("2026-03-01")
        ];

        var members = await _service.MembersAsync(run.Id, all, default);
        var lines = await LinesAsync(run, [.. all.Where(employee => members.Contains(employee.Id))]);
        var refused = await SaveAsync(run.Id, clean, Data(), null);
        var recorded = await SaveAsync(
            run.Id, off with { TerminationDate = left }, Data() with { Dependents = 1 }, saved.Version);

        Assert.Equal(all.Skip(1).Select(employee => employee.Id), lines.Select(line => line.EmploymentId));
        Assert.Equal(["payroll.employment_terminated"], lines[0].Impediments);
        // Quem já está fora da folha não é impedido, mas o alerta continua.
        Assert.Empty(lines[1].Impediments);
        Assert.Contains("payroll.employment_terminated", lines[1].Warnings);
        Assert.Equal(["payroll.employment_terminated"], lines[2].Impediments);
        Assert.Equal("payroll.employment_not_in_run", refused.Error.Code);
        Assert.Equal("payroll.employment_terminated", recorded.Error.Code);
    }

    private static EmploymentFacts Left(string termination) =>
        Employee() with { TerminationDate = DateOnly.ParseExact(termination, "yyyy-MM-dd") };

    private static EmploymentFacts Employee(string admission = "2025-03-10") => new(
        Guid.NewGuid(), Company, DateOnly.ParseExact(admission, "yyyy-MM-dd"));

    private static MovementData Data() => new(0, null, null, false, null, []);

    private async Task<RunView> CreateAsync(string competence, string paymentMonth) =>
        (await _service.CreateAsync(RunScope.All, Company, competence, paymentMonth, default)).Value;

    private Task<IReadOnlyList<MovementLine>> LinesAsync(RunView run, params EmploymentFacts[] employees) =>
        _service.LinesAsync(run, employees, default);

    private Task<Result<MovementLine>> SaveAsync(
        Guid run, EmploymentFacts employee, MovementData data, string? version, RunScope? scope = null) =>
        _service.SaveMovementAsync(scope ?? RunScope.All, run, employee, data, version, Author, default);

    internal sealed class FakeStore : IRunStore
    {
        private readonly List<PayrollRun> _runs = [];
        private readonly List<Movement> _movements = [];
        private PayrollRun? _newRun;
        private Movement? _newMovement;

        public List<MovementChange> Changes { get; } = [];

        /// <summary>Vínculos com cálculo gravado, por folha.</summary>
        public HashSet<(Guid RunId, Guid EmploymentId)> Calculated { get; } = [];

        public OfficeId OfficeId { get; } = OfficeId.New();

        public Task<PayrollRun?> FindRunAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(_runs.SingleOrDefault(run => run.Id == id));

        public Task<PayrollRun?> FindRunAsync(
            CompanyId companyId, Competencia competence, RunKind kind, CancellationToken cancellationToken) =>
            Task.FromResult(_runs.SingleOrDefault(
                run => run.CompanyId == companyId && run.Competence == competence && run.Kind == kind));

        public Task<(IReadOnlyList<PayrollRun> Items, int Total)> ListRunsAsync(
            CompanyId companyId, int skip, int take, CancellationToken cancellationToken)
        {
            var found = _runs.Where(run => run.CompanyId == companyId).ToList();
            return Task.FromResult<(IReadOnlyList<PayrollRun>, int)>(
                ([.. found.Skip(skip).Take(take)], found.Count));
        }

        public Task<IReadOnlyList<Movement>> ListMovementsAsync(
            Guid runId, IReadOnlyCollection<Guid> employmentIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Movement>>(
                [.. _movements.Where(m => m.RunId == runId && employmentIds.Contains(m.EmploymentId))]);

        public Task<IReadOnlySet<Guid>> ListRecordedAsync(
            Guid runId, IReadOnlyCollection<Guid> employmentIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<Guid>>(employmentIds
                .Where(id => Calculated.Contains((runId, id))
                    || _movements.Any(m => m.RunId == runId && m.EmploymentId == id))
                .ToHashSet());

        public Task<IReadOnlyDictionary<Guid, int>> EarlierDependentsAsync(
            PayrollRun run, IReadOnlyCollection<Guid> employmentIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, int>>(_movements
                .Join(_runs, m => m.RunId, r => r.Id, (movement, earlier) => (movement, earlier))
                .Where(x => x.earlier.CompanyId == run.CompanyId && x.earlier.Competence < run.Competence
                    && employmentIds.Contains(x.movement.EmploymentId))
                .GroupBy(x => x.movement.EmploymentId)
                .ToDictionary(g => g.Key, g => g.MaxBy(x => x.earlier.Competence).movement.Dependents));

        public Task<(IReadOnlyList<MovementChangeView> Items, int Total)> ListChangesAsync(
            RunScope scope, CompanyId? companyId, Guid? employmentId, int skip, int take,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Add(PayrollRun run) => _newRun = run;

        public void Add(Movement movement) => _newMovement = movement;

        public void Add(MovementChange change) => Changes.Add(change);

        // Cada alteração registrada vale uma versão nova do movimento.
        public uint VersionOf(object entity) => entity is Movement movement
            ? (uint)Changes.Count(change => change.MovementId == movement.Id)
            : 1;

        public Task<RunSaveOutcome> SaveAsync(CancellationToken cancellationToken)
        {
            if (_newRun is { } run)
            {
                _newRun = null;
                if (_runs.Any(r => r.CompanyId == run.CompanyId && r.Competence == run.Competence))
                {
                    return Task.FromResult(RunSaveOutcome.DuplicateRun);
                }

                _runs.Add(run);
            }

            if (_newMovement is { } movement)
            {
                _newMovement = null;
                _movements.Add(movement);
            }

            return Task.FromResult(RunSaveOutcome.Saved);
        }
    }
}
