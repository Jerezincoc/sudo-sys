using SudoSys.Registry.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain.Tests;

public sealed class TerminationTests
{
    private static readonly OfficeId Office = OfficeId.New();
    private static readonly Authorship Hiring = new(Guid.NewGuid(), new DateTimeOffset(2026, 3, 2, 12, 0, 0, TimeSpan.Zero));
    private static readonly Authorship Later = new(Guid.NewGuid(), new DateTimeOffset(2026, 8, 5, 12, 0, 0, TimeSpan.Zero));
    private static readonly DateOnly Leaving = new(2026, 8, 14);

    private static Employment Hired()
    {
        var company = Company.Create(Office, "Empresa Fictícia", Cnpj.Create("12ABC34501DE35").Value).Value;
        var person = Person.Create(Office, "Pessoa de Teste", Cpf.Create("12345678909").Value).Value;
        return Employment.Create(company, person, new DateOnly(2026, 3, 16), new Money(1000), "Auxiliar", Hiring).Value;
    }

    [Fact]
    public void DesligamentoGravaDataEMotivoComTrilha()
    {
        var employment = Hired();

        var result = employment.ChangeTermination(Leaving, "  Pedido de demissão  ", Later);

        Assert.True(result.IsSuccess);
        Assert.Equal((Leaving, "Pedido de demissão"), (employment.TerminationDate, employment.TerminationReason));
        var change = Assert.Single(employment.TerminationChanges);
        Assert.Equal((null, Leaving), (change.DateBefore, change.DateAfter));
        Assert.Equal((null, "Pedido de demissão"), (change.ReasonBefore, change.ReasonAfter));
        Assert.Equal((Later.UserId, Later.At), (change.ChangedBy, change.ChangedAt));
    }

    [Fact]
    public void CorrecaoERemocaoGuardamOAntesEODepois()
    {
        var employment = Hired();
        employment.ChangeTermination(Leaving, "Pedido", Later);

        employment.ChangeTermination(Leaving.AddDays(1), "Data certa", Later);
        var removed = employment.ChangeTermination(null, null, Later);

        Assert.True(removed.IsSuccess);
        Assert.Null(employment.TerminationDate);
        Assert.Null(employment.TerminationReason);
        Assert.Equal(3, employment.TerminationChanges.Count);
        var last = employment.TerminationChanges.Last();
        Assert.Equal((Leaving.AddDays(1), null), (last.DateBefore, last.DateAfter));
        Assert.Equal(("Data certa", null), (last.ReasonBefore, last.ReasonAfter));
    }

    [Fact]
    public void RepetirOMesmoNaoGeraTrilha()
    {
        var employment = Hired();
        employment.ChangeTermination(null, null, Later);
        employment.ChangeTermination(Leaving, "Pedido", Later);

        employment.ChangeTermination(Leaving, "Pedido", Later);

        Assert.Single(employment.TerminationChanges);
    }

    [Fact]
    public void RecusaDataAnteriorAAdmissaoEMotivoAusente()
    {
        var employment = Hired();

        var early = employment.ChangeTermination(new DateOnly(2026, 3, 15), "Pedido", Later);
        var silent = employment.ChangeTermination(Leaving, "  ", Later);
        var sameDay = employment.ChangeTermination(new DateOnly(2026, 3, 16), "Experiência", Later);

        Assert.Equal("employment.termination_before_admission", early.Error.Code);
        Assert.Equal("employment.termination_reason.invalid", silent.Error.Code);
        Assert.True(sameDay.IsSuccess);
    }

    [Fact]
    public void AdmissaoNaoPodeUltrapassarODesligamento()
    {
        var employment = Hired();
        employment.ChangeTermination(new DateOnly(2026, 3, 20), "Pedido", Later);

        var refused = employment.ChangeAdmission(new DateOnly(2026, 3, 21), Later);

        Assert.Equal("employment.admission_after_termination", refused.Error.Code);
        Assert.Equal(new DateOnly(2026, 3, 16), employment.AdmissionDate);
    }
}
