using SudoSys.Registry.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain.Tests;

public sealed class SalaryHistoryTests
{
    private static readonly OfficeId Office = OfficeId.New();
    private static readonly Authorship Hiring = new(Guid.NewGuid(), new DateTimeOffset(2026, 3, 2, 12, 0, 0, TimeSpan.Zero));
    private static readonly Authorship Later = new(Guid.NewGuid(), new DateTimeOffset(2026, 8, 5, 12, 0, 0, TimeSpan.Zero));

    private static Competencia Month(string text) => Competencia.Parse(text).Value;

    private static Employment Hired()
    {
        var company = Company.Create(Office, "Empresa Fictícia", Cnpj.Create("12ABC34501DE35").Value).Value;
        var person = Person.Create(Office, "Pessoa de Teste", Cpf.Create("12345678909").Value).Value;
        return Employment.Create(company, person, new DateOnly(2026, 3, 16), new Money(1000), "Auxiliar", Hiring).Value;
    }

    [Fact]
    public void AdmissaoCriaOPrimeiroRegistroNaCompetenciaDaAdmissao()
    {
        var record = Assert.Single(Hired().Salaries);

        Assert.Equal(Month("03/2026"), record.EffectiveFrom);
        Assert.Equal(new Money(1000), record.BaseSalary);
        Assert.Equal("Auxiliar", record.JobTitle);
        Assert.Equal(Hiring.UserId, record.CreatedBy);
        Assert.Equal(Hiring.At, record.CreatedAt);
    }

    [Fact]
    public void MudancaCriaRegistroNovoSemReescreverOPassado()
    {
        var employment = Hired();

        var changed = employment.ChangeSalary(Month("08/2026"), new Money(2000), "Analista", "Promoção", Later);

        Assert.True(changed.IsSuccess);
        Assert.Equal(2, employment.Salaries.Count);
        Assert.Empty(employment.Corrections);
        Assert.Equal(new Money(1000), employment.SalaryAt(Month("07/2026")).BaseSalary);
        Assert.Equal(new Money(2000), employment.SalaryAt(Month("08/2026")).BaseSalary);
        Assert.Equal("Analista", employment.SalaryAt(Month("12/2027")).JobTitle);
        Assert.Equal("Promoção", employment.SalaryAt(Month("08/2026")).Reason);
    }

    [Fact]
    public void AntesDoPrimeiroRegistroValeOPrimeiro() =>
        Assert.Equal(new Money(1000), Hired().SalaryAt(Month("01/2026")).BaseSalary);

    [Fact]
    public void CorrecaoDaMesmaVigenciaFicaAuditadaComAntesEDepois()
    {
        var employment = Hired();

        var changed = employment.ChangeSalary(Month("03/2026"), new Money(1100), "Assistente", "Erro de digitação", Later);

        Assert.True(changed.IsSuccess);
        var record = Assert.Single(employment.Salaries);
        Assert.Equal(new Money(1100), record.BaseSalary);
        Assert.Equal(Hiring.UserId, record.CreatedBy);
        var correction = Assert.Single(employment.Corrections);
        Assert.Equal(record.Id, correction.SalaryRecordId);
        Assert.Equal(new Money(1000), correction.SalaryBefore);
        Assert.Equal(new Money(1100), correction.SalaryAfter);
        Assert.Equal("Auxiliar", correction.JobTitleBefore);
        Assert.Equal("Assistente", correction.JobTitleAfter);
        Assert.Equal("Erro de digitação", correction.ReasonAfter);
        Assert.Equal(Later.UserId, correction.ChangedBy);
        Assert.Equal(Later.At, correction.ChangedAt);
    }

    [Fact]
    public void RegravarOsMesmosValoresNaoMudaNada()
    {
        var employment = Hired();
        var revision = employment.SalaryRevision;

        var changed = employment.ChangeSalary(Month("03/2026"), new Money(1000), " Auxiliar ", null, Later);

        Assert.True(changed.IsSuccess);
        Assert.Empty(employment.Corrections);
        Assert.Equal(revision, employment.SalaryRevision);
    }

    [Fact]
    public void VigenciaAnteriorAAdmissaoEhRecusada()
    {
        var employment = Hired();

        var changed = employment.ChangeSalary(Month("02/2026"), new Money(2000), "Analista", null, Later);

        Assert.Equal("salary.effective_before_admission", changed.Error.Code);
        Assert.Single(employment.Salaries);
    }

    [Theory]
    [InlineData(0, "Analista", null, "employment.base_salary.invalid")]
    [InlineData(10, "  ", null, "employment.job_title.invalid")]
    [InlineData(10, "Analista", "com\nquebra", "salary.reason.invalid")]
    public void MudancaInvalidaEhRecusada(int salary, string title, string? reason, string code)
    {
        var employment = Hired();

        var changed = employment.ChangeSalary(Month("08/2026"), new Money(salary), title, reason, Later);

        Assert.Equal(code, changed.Error.Code);
        Assert.Single(employment.Salaries);
    }

    [Theory]
    [InlineData(2026, 1)]
    [InlineData(2026, 5)]
    public void MudarAAdmissaoMoveOPrimeiroRegistroEAudita(int year, int month)
    {
        var employment = Hired();

        var changed = employment.ChangeAdmission(new DateOnly(year, month, 1), Later);

        Assert.True(changed.IsSuccess);
        var expected = Competencia.Create(year, month).Value;
        Assert.Equal(expected, Assert.Single(employment.Salaries).EffectiveFrom);
        var correction = Assert.Single(employment.Corrections);
        Assert.Equal(Month("03/2026"), correction.EffectiveFromBefore);
        Assert.Equal(expected, correction.EffectiveFromAfter);
    }

    [Fact]
    public void AdmissaoNaoPodeUltrapassarOutroRegistro()
    {
        var employment = Hired();
        Assert.True(employment.ChangeSalary(Month("05/2026"), new Money(2000), "Analista", null, Later).IsSuccess);

        var changed = employment.ChangeAdmission(new DateOnly(2026, 5, 4), Later);

        Assert.Equal("salary.admission_conflicts_with_history", changed.Error.Code);
        Assert.Equal(new DateOnly(2026, 3, 16), employment.AdmissionDate);
        Assert.Empty(employment.Corrections);
    }
}
