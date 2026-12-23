using SudoSys.Registry.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain.Tests;

public sealed class EntityTests
{
    private static readonly OfficeId Office = OfficeId.New();
    private static readonly Cnpj ValidCnpj = Cnpj.Create("12ABC34501DE35").Value;
    private static readonly Cpf ValidCpf = Cpf.Create("12345678909").Value;
    private static readonly DateOnly Admission = new(2026, 3, 2);
    private static readonly Authorship Author = new(Guid.NewGuid(), DateTimeOffset.UnixEpoch);

    [Fact]
    public void EmpresaGuardaRazaoSocialSemEspacosNasPontas()
    {
        var company = Company.Create(Office, "  Empresa Fictícia Ltda  ", ValidCnpj).Value;

        Assert.Equal("Empresa Fictícia Ltda", company.LegalName);
        Assert.Equal(Office, company.OfficeId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("com\u0000nulo")]
    [InlineData("com\nquebra")]
    public void NomesInvalidosSaoRecusados(string? name)
    {
        Assert.True(Company.Create(Office, name, ValidCnpj).IsFailure);
        Assert.True(Person.Create(Office, name, ValidCpf).IsFailure);
    }

    [Fact]
    public void NomeLongoDemaisEhRecusado() =>
        Assert.True(Person.Create(Office, new string('a', 151), ValidCpf).IsFailure);

    [Fact]
    public void VinculoLigaPessoaEEmpresaDoMesmoEscritorio()
    {
        var company = Company.Create(Office, "Empresa Fictícia", ValidCnpj).Value;
        var person = Person.Create(Office, "Pessoa de Teste", ValidCpf).Value;

        var employment = Employment.Create(company, person, Admission, new Money(2500.50m), "Auxiliar", Author).Value;

        Assert.Equal(company.Id, employment.CompanyId);
        Assert.Equal(person.Id, employment.PersonId);
        Assert.Equal(new Money(2500.50m), Assert.Single(employment.Salaries).BaseSalary);
    }

    [Fact]
    public void VinculoEntreEscritoriosDiferentesEhRecusado()
    {
        var company = Company.Create(Office, "Empresa Fictícia", ValidCnpj).Value;
        var person = Person.Create(OfficeId.New(), "Pessoa de Teste", ValidCpf).Value;

        Assert.True(Employment.Create(company, person, Admission, new Money(1000), "Auxiliar", Author).IsFailure);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1000.001")]
    [InlineData("1000000000")]
    public void SalarioInvalidoEhRecusadoSemArredondar(string salary)
    {
        var company = Company.Create(Office, "Empresa Fictícia", ValidCnpj).Value;
        var person = Person.Create(Office, "Pessoa de Teste", ValidCpf).Value;

        var result = Employment.Create(
            company, person, Admission,
            new Money(decimal.Parse(salary, System.Globalization.CultureInfo.InvariantCulture)), "Auxiliar", Author);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public void EdicaoRecusadaNaoAlteraOVinculo()
    {
        var company = Company.Create(Office, "Empresa Fictícia", ValidCnpj).Value;
        var person = Person.Create(Office, "Pessoa de Teste", ValidCpf).Value;
        var employment = Employment.Create(company, person, Admission, new Money(1000), "Auxiliar", Author).Value;

        Assert.True(employment.ChangeAdmission(new DateOnly(1800, 1, 1), Author).IsFailure);
        Assert.Equal(Admission, employment.AdmissionDate);
    }
}
