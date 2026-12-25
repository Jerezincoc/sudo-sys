using SudoSys.Registry.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain.Tests;

public sealed class LeaveTests
{
    private static readonly OfficeId Office = OfficeId.New();
    private static readonly Authorship Author = new(Guid.NewGuid(), new DateTimeOffset(2026, 8, 5, 12, 0, 0, TimeSpan.Zero));

    private static Employment Hired()
    {
        var company = Company.Create(Office, "Empresa Fictícia", Cnpj.Create("12ABC34501DE35").Value).Value;
        var person = Person.Create(Office, "Pessoa de Teste", Cpf.Create("12345678909").Value).Value;
        return Employment.Create(company, person, new DateOnly(2024, 3, 1), new Money(1000), "Auxiliar", Author).Value;
    }

    private static LeaveData Sickness(DateOnly start, DateOnly? end) => new("03", start, end, null, null, 0, null);

    private static LeaveData Vacation(DateOnly start, int days, int sold = 0) => new(
        LeaveReasons.Vacation, start, start.AddDays(days - 1), new DateOnly(2024, 3, 1), new DateOnly(2025, 2, 28),
        sold, null);

    [Fact]
    public void RegistraAfastamentoSemRetornoEContaOsDiasQuandoEncerrado()
    {
        var employment = Hired();
        var open = employment.RecordLeave(Sickness(new(2026, 5, 4), null), Author).Value;

        Assert.Null(open.Days);
        var closed = employment.ChangeLeave(open.Id, Sickness(new(2026, 5, 4), new(2026, 5, 8)));

        Assert.True(closed.IsSuccess);
        Assert.Equal(5, open.Days);
        Assert.Equal(2, employment.LeaveRevision);
    }

    [Theory]
    [InlineData("99", "2026-05-04", "2026-05-08", "leave.reason.invalid")]
    [InlineData("03", "2026-05-04", "2026-05-03", "leave.end_before_start")]
    [InlineData("03", "2024-02-28", "2026-05-08", "leave.before_admission")]
    [InlineData("15", "2026-05-04", "2026-05-08", "vacation.acquisition_invalid")]
    public void RecusaDadosInvalidos(string reason, string start, string end, string code)
    {
        var result = Hired().RecordLeave(
            new(reason, DateOnly.Parse(start, null), DateOnly.Parse(end, null), null, null, 0, null), Author);

        Assert.Equal(code, result.Error.Code);
    }

    [Fact]
    public void RecusaPeriodosSobrepostosEAceitaDepoisDeCancelar()
    {
        var employment = Hired();
        var first = employment.RecordLeave(Sickness(new(2026, 5, 4), null), Author).Value;

        var overlapping = employment.RecordLeave(Sickness(new(2027, 1, 1), new(2027, 1, 2)), Author);
        var cancelled = employment.CancelLeave(first.Id, "Lançado no empregado errado");
        var again = employment.RecordLeave(Sickness(new(2027, 1, 1), new(2027, 1, 2)), Author);

        Assert.Equal("leave.overlap", overlapping.Error.Code);
        Assert.True(cancelled.IsSuccess);
        Assert.True(again.IsSuccess);
        Assert.Equal("leave.cancelled", employment.CancelLeave(first.Id, "De novo").Error.Code);
    }

    [Fact]
    public void FeriasNaoPassamDe30DiasNemDe10VendidosPorPeriodoAquisitivo()
    {
        var employment = Hired();
        var first = employment.RecordLeave(Vacation(new(2025, 4, 1), 14, sold: 6), Author).Value;

        var tooSold = employment.RecordLeave(Vacation(new(2025, 7, 1), 5, sold: 5), Author);
        var tooLong = employment.RecordLeave(Vacation(new(2025, 7, 1), 11), Author);
        var rest = employment.RecordLeave(Vacation(new(2025, 7, 1), 10), Author);
        // A própria correção não conta duas vezes.
        var corrected = employment.ChangeLeave(first.Id, Vacation(new(2025, 4, 1), 15, sold: 5));

        Assert.Equal("vacation.sold_days_invalid", tooSold.Error.Code);
        Assert.Equal("vacation.too_many_days", tooLong.Error.Code);
        Assert.True(rest.IsSuccess);
        Assert.True(corrected.IsSuccess);
    }

    [Fact]
    public void DesligamentoEAdmissaoNaoPassamPorCimaDeAfastamento()
    {
        var employment = Hired();
        employment.RecordLeave(Sickness(new(2026, 5, 4), new(2026, 5, 8)), Author);

        var terminated = employment.ChangeTermination(new(2026, 5, 6), "Pedido", Author);
        var admitted = employment.ChangeAdmission(new(2026, 6, 1), Author);
        var after = employment.ChangeTermination(new(2026, 5, 8), "Pedido", Author);

        Assert.Equal("employment.termination_conflicts_with_leave", terminated.Error.Code);
        Assert.Equal("employment.admission_conflicts_with_leave", admitted.Error.Code);
        Assert.True(after.IsSuccess);
        Assert.Equal(
            "leave.after_termination",
            employment.RecordLeave(Sickness(new(2026, 6, 1), null), Author).Error.Code);
    }
}
