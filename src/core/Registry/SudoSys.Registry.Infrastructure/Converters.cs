using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SudoSys.Registry.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Infrastructure;

internal sealed class OfficeIdConverter() : ValueConverter<OfficeId, Guid>(id => id.Value, value => OfficeId.From(value).Value);

internal sealed class CompanyIdConverter() : ValueConverter<CompanyId, Guid>(id => id.Value, value => CompanyId.From(value).Value);

internal sealed class PersonIdConverter() : ValueConverter<PersonId, Guid>(id => id.Value, value => PersonId.From(value).Value);

internal sealed class EmploymentIdConverter() : ValueConverter<EmploymentId, Guid>(id => id.Value, value => EmploymentId.From(value).Value);

internal sealed class CnpjConverter() : ValueConverter<Cnpj, string>(cnpj => cnpj.Value, value => Cnpj.Create(value).Value);

internal sealed class CpfConverter() : ValueConverter<Cpf, string>(cpf => cpf.Value, value => Cpf.Create(value).Value);

internal sealed class CompetenciaConverter() : ValueConverter<Competencia, DateOnly>(
    competence => new DateOnly(competence.Year, competence.Month, 1),
    date => Competencia.Create(date.Year, date.Month).Value);

internal sealed class MoneyConverter() : ValueConverter<Money, decimal>(money => money.Amount, value => new Money(value));
