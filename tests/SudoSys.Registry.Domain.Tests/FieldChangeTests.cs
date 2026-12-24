using SudoSys.Registry.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain.Tests;

public sealed class FieldChangeTests
{
    private static readonly OfficeId Office = OfficeId.New();
    private static readonly Authorship Author =
        new(Guid.NewGuid(), new DateTimeOffset(2026, 3, 2, 9, 0, 0, TimeSpan.FromHours(-3)));

    private static Company NewCompany() =>
        Company.Create(Office, "Empresa Fictícia", Cnpj.Create("12ABC34501DE35").Value).Value;

    private static Person NewPerson() =>
        Person.Create(Office, "Pessoa de Teste", Cpf.Create("12345678909").Value).Value;

    [Fact]
    public void CriacaoRegistraCadaCampoSemValorAnterior()
    {
        var company = NewCompany();

        var changes = FieldChange.Between(null, company.Snapshot(), Author);

        Assert.Equal(
            [("legalName", null, "Empresa Fictícia"), ("cnpj", null, "12ABC34501DE35")],
            changes.Select(change => (change.Field, change.Before, change.After)));
        Assert.All(changes, change =>
        {
            Assert.Equal(
                (ChangeOperation.Created, RecordType.Company, company.Id.Value, company.Id),
                (change.Operation, change.RecordType, change.RecordId, change.CompanyId));
            Assert.Equal((Office, Author.UserId), (change.OfficeId, change.ChangedBy));
            Assert.Equal(TimeSpan.Zero, change.ChangedAt.Offset);
            Assert.Equal(Author.At, change.ChangedAt);
        });
    }

    [Fact]
    public void EdicaoRegistraSoOQueMudou()
    {
        var person = NewPerson();
        var before = person.Snapshot();
        person.Change("Outro Nome", person.Cpf);

        var change = Assert.Single(FieldChange.Between(before, person.Snapshot(), Author));

        Assert.Equal(
            (ChangeOperation.Updated, "name", "Pessoa de Teste", "Outro Nome"),
            (change.Operation, change.Field, change.Before, change.After));
        Assert.Null(change.CompanyId);
        Assert.Empty(FieldChange.Between(person.Snapshot(), person.Snapshot(), Author));
    }

    [Fact]
    public void OVinculoRegistraPessoaEAdmissaoDentroDaEmpresa()
    {
        var company = NewCompany();
        var person = NewPerson();
        var employment = Employment.Create(
            company, person, new DateOnly(2026, 3, 16), new Money(1000), "Auxiliar", Author).Value;

        var changes = FieldChange.Between(null, employment.Snapshot(), Author);

        Assert.Equal(
            [("personId", person.Id.Value.ToString()), ("admissionDate", "2026-03-16")],
            changes.Select(change => (change.Field, change.After!)));
        Assert.All(changes, change => Assert.Equal(company.Id, change.CompanyId));
    }
}
