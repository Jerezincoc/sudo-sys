using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application.Tests;

public class PreviousEntriesTests
{
    private static readonly CompanyId Company = CompanyId.New();
    private static readonly Guid Author = Guid.NewGuid();
    private static readonly EmploymentFacts Ana = Facts();
    private static readonly EmploymentFacts Bia = Facts();
    private static readonly EmploymentFacts Caio = Facts();

    private readonly PayrollRunServiceTests.FakeStore _store = new();
    private readonly PayrollRunService _service;

    public PreviousEntriesTests() => _service = new PayrollRunService(
        _store, new PayrollRunServiceTests.Legal(), TimeProvider.System);

    [Fact]
    public async Task PreviaListaQuemTinhaLancamentoEDizQuemSeraPulado()
    {
        var december = await OpenAsync("12/2025");
        var january = await OpenAsync("01/2026");
        await SaveAsync(december, Ana, Data(entry: "Hora extra"));
        await SaveAsync(december, Bia, Data(entry: "Vale"));
        await SaveAsync(december, Caio, Data());
        await SaveAsync(january, Bia, Data(dependents: 1));

        var preview = (await PreviewAsync(january)).Value;

        Assert.Equal(("12/2025", december), (preview.PreviousCompetence, preview.PreviousRunId));
        Assert.Equal(
            [(Ana.Id, (CopySkip?)null), (Bia.Id, CopySkip.HasMovement)],
            preview.Items.Select(item => (item.EmploymentId, item.Skip)));
        Assert.Equal("Hora extra", Assert.Single(preview.Items[0].Entries).Description);
    }

    [Fact]
    public async Task CopiaSoOsLancamentosDosEscolhidosComTrilha()
    {
        var december = await OpenAsync("12/2025");
        var january = await OpenAsync("01/2026");
        await SaveAsync(december, Ana, Data(dependents: 2, monthSalary: 1500m, entry: "Hora extra"));
        await SaveAsync(december, Bia, Data(entry: "Vale"));
        var source = (await PreviewAsync(january)).Value.Items;
        var changes = _store.Changes.Count;

        var copied = (await CopyAsync(january, new CopySelection(Ana.Id, source[0].SourceVersion))).Value;

        Assert.Equal([Ana.Id], copied.Copied);
        Assert.Empty(copied.Skipped);
        var change = Assert.Single(_store.Changes.Skip(changes));
        Assert.Equal((Author, january, Ana.Id, (MovementContent?)null),
            (change.AuthorId, change.RunId, change.EmploymentId, change.Before));
        var content = change.After;
        // Nem o salário do mês nem "fora da folha" atravessam o mês; os dependentes são os de sempre.
        Assert.Equal((2, (Money?)null, false), (content.Dependents, content.MonthSalary, content.OffPayroll));
        Assert.Equal("Hora extra", Assert.Single(content.Entries).Description);
    }

    [Fact]
    public async Task PulaEInformaQuemJaTemMovimentoMudouNaOrigemOuEstavaForaDaFolha()
    {
        var december = await OpenAsync("12/2025");
        var january = await OpenAsync("01/2026");
        await SaveAsync(december, Ana, Data(entry: "Hora extra"));
        await SaveAsync(december, Bia, Data(entry: "Vale"));
        await SaveAsync(december, Caio, Data(entry: "Prêmio", offPayroll: true));
        var source = (await PreviewAsync(january)).Value.Items;
        Assert.Equal(CopySkip.PreviousOffPayroll, source.Single(item => item.EmploymentId == Caio.Id).Skip);
        // Depois da prévia: Ana ganha movimento no mês e o lançamento de Bia muda na origem.
        await SaveAsync(january, Ana, Data());
        await SaveAsync(december, Bia, Data(entry: "Outro"), version: "1");

        var copied = (await CopyAsync(january,
            [.. source.Select(item => new CopySelection(item.EmploymentId, item.SourceVersion))])).Value;

        Assert.Empty(copied.Copied);
        Assert.Equal(
            [(Ana.Id, CopySkip.HasMovement), (Bia.Id, CopySkip.SourceChanged), (Caio.Id, CopySkip.PreviousOffPayroll)],
            copied.Skipped.Select(item => (item.EmploymentId, item.Reason)));
    }

    [Fact]
    public async Task SemFolhaAnteriorNaoHaOQueCopiarESelecaoVaziaOuDeForaERecusada()
    {
        var january = await OpenAsync("01/2026");

        var preview = (await PreviewAsync(january)).Value;
        var empty = await CopyAsync(january);
        var outside = await CopyAsync(january, new CopySelection(Guid.NewGuid(), "1"));
        var hidden = await _service.PreviousEntriesAsync(
            new RunScope(new HashSet<CompanyId>()), january, [Ana], default);

        Assert.Equal(((Guid?)null, 0), (preview.PreviousRunId, preview.Items.Count));
        Assert.Equal("payroll.calculation.selection_empty", empty.Error.Code);
        Assert.Equal("payroll.employment_not_in_run", outside.Error.Code);
        Assert.Equal("payroll.run.not_found", hidden.Error.Code);
    }

    [Fact]
    public async Task QuemSaiuAteOFimDaCompetenciaNaoRecebeCopiaMesmoComCalculoNaFolha()
    {
        var december = await OpenAsync("12/2025");
        var january = await OpenAsync("01/2026");
        await SaveAsync(december, Ana, Data(entry: "Hora extra"));
        var departed = Ana with { TerminationDate = new DateOnly(2026, 1, 31) };

        var preview = (await _service.PreviousEntriesAsync(RunScope.All, january, [departed], default)).Value;
        var forced = await _service.CopyPreviousEntriesAsync(
            RunScope.All, january, [departed], [new CopySelection(Ana.Id, "1")], Author, default);

        Assert.Empty(preview.Items);
        Assert.Equal("payroll.employment_not_in_run", forced.Error.Code);
    }

    private static EmploymentFacts Facts() => new(Guid.NewGuid(), Company, new DateOnly(2025, 1, 1));

    private async Task<Guid> OpenAsync(string competence) =>
        (await _service.CreateAsync(RunScope.All, Company, competence, competence, default)).Value.Id;

    private static MovementData Data(
        int dependents = 0, decimal? monthSalary = null, string? entry = null, bool offPayroll = false) => new(
        dependents, monthSalary, monthSalary is null ? null : "Meio mês", offPayroll,
        offPayroll ? "Desligada" : null,
        entry is null ? [] : [new EntryData(entry, EntryType.Earning, 100m, true, true, true)]);

    private async Task SaveAsync(Guid run, EmploymentFacts employee, MovementData data, string? version = null) =>
        Assert.True((await _service.SaveMovementAsync(
            RunScope.All, run, employee, data, version, Author, default)).IsSuccess);

    private Task<Result<PreviousEntries>> PreviewAsync(Guid run) =>
        _service.PreviousEntriesAsync(RunScope.All, run, [Ana, Bia, Caio], default);

    private Task<Result<CopyOutcome>> CopyAsync(Guid run, params CopySelection[] selections) =>
        _service.CopyPreviousEntriesAsync(RunScope.All, run, [Ana, Bia, Caio], selections, Author, default);
}
