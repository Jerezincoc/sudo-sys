using SudoSys.Payroll.Domain.Tables;
using SudoSys.Payroll.Domain.Tests;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application.Tests;

public class PayslipPreviewServiceTests
{
    private static readonly PayslipPreviewRequest Request =
        new(new DateOnly(2025, 3, 1), new Money(6000.00m), "01/2026", "01/2026", 0);

    [Theory]
    [InlineData("2025-12-31", "payroll.competence_after_termination")]
    [InlineData("2026-01-30", "payroll.termination_month_not_included")]
    [InlineData("2026-01-31", "payroll.termination_month_not_included")]
    [InlineData("2026-02-01", null)]
    public async Task RespeitaODesligamento(string termination, string? code)
    {
        var result = await PreviewAsync(
            Request with { TerminationDate = DateOnly.ParseExact(termination, "yyyy-MM-dd") });

        Assert.Equal(code, result.IsSuccess ? null : result.Error.Code);
    }

    [Fact]
    public async Task CalculaComAsTabelasCarregadas()
    {
        var preview = (await PreviewAsync(Request)).Value;

        Assert.Equal(641.51m, preview.Payslip.Inss.Total.Amount);
        Assert.Equal(385.10m, preview.Payslip.Irrf.Total.Amount);
        Assert.Equal(4973.39m, preview.Payslip.Net.Amount);
        Assert.Equal(480.00m, preview.Payslip.Fgts.Total.Amount);
    }

    [Fact]
    public async Task InformaAsTabelasUsadasEQueNaoForamConferidas()
    {
        var preview = (await PreviewAsync(Request)).Value;

        Assert.Equal(["inss", "irrf", "fgts"], preview.Tables.Select(table => table.Tax));
        Assert.All(preview.Tables, table => Assert.False(table.OfficiallyVerified));
        Assert.Equal("01/2026", preview.Tables[0].EffectiveFrom.ToString());
    }

    [Theory]
    [InlineData(null, "01/2026", 0, "competencia.invalid")]
    [InlineData("1/2026", "01/2026", 0, "competencia.invalid")]
    [InlineData("01/2026", "13/2026", 0, "payroll.payment_month_invalid")]
    [InlineData("01/2026", "01/2026", null, "payroll.dependents_invalid")]
    [InlineData("01/2026", "01/2026", -1, "payroll.dependents_invalid")]
    [InlineData("01/2026", "01/2026", 100, "payroll.dependents_invalid")]
    public async Task RecusaEntradaInvalida(string? competence, string? paymentMonth, int? dependents, string code)
    {
        var result = await PreviewAsync(Request with
        {
            Competence = competence,
            PaymentMonth = paymentMonth,
            Dependents = dependents,
        });

        Assert.Equal(code, result.Error.Code);
    }

    [Fact]
    public async Task Aceita99Dependentes() =>
        Assert.True((await PreviewAsync(Request with { Dependents = 99 })).IsSuccess);

    [Theory]
    [InlineData(2026, 2, 1, "payroll.competence_before_admission")]
    [InlineData(2027, 1, 1, "payroll.competence_before_admission")]
    [InlineData(2026, 1, 2, "payroll.admission_proration_not_implemented")]
    [InlineData(2026, 1, 31, "payroll.admission_proration_not_implemented")]
    public async Task RecusaCompetenciaQueAAdmissaoNaoPermite(int year, int month, int day, string code)
    {
        var result = await PreviewAsync(Request with { AdmissionDate = new DateOnly(year, month, day) });

        Assert.Equal(code, result.Error.Code);
    }

    [Fact]
    public async Task AdmissaoNoPrimeiroDiaDoMesCalculaOMesInteiro() =>
        Assert.True((await PreviewAsync(Request with { AdmissionDate = new DateOnly(2026, 1, 1) })).IsSuccess);

    [Fact]
    public async Task VigenciaAusenteEErro()
    {
        var result = await PreviewAsync(Request with { PaymentMonth = "04/2025" });

        Assert.Equal("payroll.irrf_table_not_found", result.Error.Code);
    }

    [Fact]
    public async Task SemTabelaCarregadaNaoCalcula()
    {
        var service = new PayslipPreviewService(new Store(new LegalTables(new PayrollTables([], [], []), [])));

        var result = await service.PreviewAsync(Request, default);

        Assert.Equal("payroll.inss_table_not_found", result.Error.Code);
    }

    [Theory]
    [InlineData("01/2026", "01/2026", "")]
    [InlineData("12/2026", "01/2027", "table_from_previous_year:irrf")]
    [InlineData("01/2027", "01/2027", "table_from_previous_year:inss,table_from_previous_year:irrf")]
    [InlineData("02/2026", "01/2026", "payment_before_competence:")]
    [InlineData("01/2027", "12/2026", "table_from_previous_year:inss,payment_before_competence:")]
    public async Task AvisaSemImpedirOCalculo(string competence, string paymentMonth, string expected)
    {
        var result = await PreviewAsync(Request with { Competence = competence, PaymentMonth = paymentMonth });

        Assert.Equal(expected, string.Join(',', result.Value.Warnings.Select(
            warning => $"{warning.Code.Replace("payroll.", string.Empty, StringComparison.Ordinal)}:{warning.Tax}")));
    }

    private static Task<Result<PayslipPreview>> PreviewAsync(PayslipPreviewRequest request) =>
        new PayslipPreviewService(new Store(new LegalTables(OfficialTables.All, []))).PreviewAsync(request, default);

    private sealed class Store(LegalTables tables) : ILegalTableStore
    {
        public Task<LegalTables> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(tables);
    }
}
