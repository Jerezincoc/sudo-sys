using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SudoSys.Registry.Application;
using SudoSys.Registry.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Infrastructure;

internal sealed class RegistryStore(RegistryDbContext context) : IRegistryStore
{
    public OfficeId OfficeId => context.RequiredOfficeId;

    public async Task<(IReadOnlyList<Company> Items, int Total)> ListCompaniesAsync(
        CompanyAccess access, int skip, int take, CancellationToken cancellationToken)
    {
        var query = context.Set<Company>().AsQueryable();
        if (access.Only is not null)
        {
            var allowed = access.Only.ToList();
            query = query.Where(company => allowed.Contains(company.Id));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(company => company.LegalName).ThenBy(company => company.Id)
            .Skip(skip).Take(take).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<(IReadOnlyList<(Employment Employment, Person Person)> Items, int Total)> ListEmploymentsAsync(
        CompanyAccess access, CompanyId? companyId, DateOnly? admittedUpTo, int skip, int take,
        CancellationToken cancellationToken)
    {
        var query = Employments(access, companyId, admittedUpTo);
        var total = await query.CountAsync(cancellationToken);
        return (await LoadAsync(Named(query).Skip(skip).Take(take), cancellationToken), total);
    }

    public Task<IReadOnlyList<(Employment Employment, Person Person)>> ListAllEmploymentsAsync(
        CompanyAccess access, CompanyId companyId, DateOnly? admittedUpTo, CancellationToken cancellationToken) =>
        LoadAsync(Named(Employments(access, companyId, admittedUpTo)), cancellationToken);

    private IQueryable<Employment> Employments(CompanyAccess access, CompanyId? companyId, DateOnly? admittedUpTo)
    {
        var query = context.Set<Employment>().AsQueryable();
        if (access.Only is not null)
        {
            var allowed = access.Only.ToList();
            query = query.Where(employment => allowed.Contains(employment.CompanyId));
        }

        if (companyId is { } filter)
        {
            query = query.Where(employment => employment.CompanyId == filter);
        }

        if (admittedUpTo is { } limit)
        {
            query = query.Where(employment => employment.AdmissionDate <= limit);
        }

        return query;
    }

    // Por nome e, no empate, pelo vínculo: a ordem tem de ser estável.
    private IQueryable<NamedEmployment> Named(IQueryable<Employment> query) => query
        .Join(context.Set<Person>(), employment => employment.PersonId, person => person.Id,
            (employment, person) => new NamedEmployment { Employment = employment, Person = person })
        .OrderBy(row => row.Person.Name).ThenBy(row => row.Employment.Id);

    private async Task<IReadOnlyList<(Employment Employment, Person Person)>> LoadAsync(
        IQueryable<NamedEmployment> query, CancellationToken cancellationToken)
    {
        var rows = await query.ToListAsync(cancellationToken);
        // Uma consulta para todos; o EF liga cada registro ao seu vínculo.
        var ids = rows.Select(row => row.Employment.Id).ToList();
        await context.Set<SalaryRecord>().Where(record => ids.Contains(record.EmploymentId))
            .LoadAsync(cancellationToken);
        return [.. rows.Select(row => (row.Employment, row.Person))];
    }

    private sealed class NamedEmployment
    {
        public required Employment Employment { get; init; }

        public required Person Person { get; init; }
    }

    public Task<Company?> FindCompanyAsync(CompanyId id, CancellationToken cancellationToken) =>
        context.Set<Company>().SingleOrDefaultAsync(company => company.Id == id, cancellationToken);

    public async Task<(Employment Employment, Person Person)?> FindEmploymentAsync(
        EmploymentId id, CancellationToken cancellationToken)
    {
        var employment = await context.Set<Employment>()
            .Include(candidate => candidate.Salaries)
            .Include(candidate => candidate.Leaves)
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (employment is null)
        {
            return null;
        }

        var person = await context.Set<Person>()
            .SingleAsync(candidate => candidate.Id == employment.PersonId, cancellationToken);
        return (employment, person);
    }

    public Task<Person?> FindPersonByCpfAsync(Cpf cpf, CancellationToken cancellationToken) =>
        context.Set<Person>().SingleOrDefaultAsync(person => person.Cpf == cpf, cancellationToken);

    public async Task<IReadOnlyList<Person>> ListPeopleByCpfAsync(
        IReadOnlyCollection<Cpf> cpfs, CancellationToken cancellationToken)
    {
        var wanted = cpfs.ToList();
        return await context.Set<Person>().Where(person => wanted.Contains(person.Cpf)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlySet<PersonId>> ListEmployedAtAsync(
        CompanyId companyId, IReadOnlyCollection<PersonId> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.ToList();
        return await context.Set<Employment>()
            .Where(employment => employment.CompanyId == companyId && wanted.Contains(employment.PersonId))
            .Select(employment => employment.PersonId)
            .ToHashSetAsync(cancellationToken);
    }

    public async Task<CompanyId?> FindCompanyIdByCnpjAsync(Cnpj cnpj, CancellationToken cancellationToken) =>
        (await context.Set<Company>().AsNoTracking()
            .SingleOrDefaultAsync(company => company.Cnpj == cnpj, cancellationToken))?.Id;

    public async Task<bool> IsEmployedWithinAsync(
        PersonId id, CompanyAccess access, CancellationToken cancellationToken)
    {
        var query = context.Set<Employment>().Where(employment => employment.PersonId == id);
        if (access.Only is not null)
        {
            var allowed = access.Only.ToList();
            query = query.Where(employment => allowed.Contains(employment.CompanyId));
        }

        return await query.AnyAsync(cancellationToken);
    }

    public async Task<bool> IsEmployedOutsideAsync(
        PersonId id, CompanyAccess access, CancellationToken cancellationToken)
    {
        if (access.Only is null)
        {
            return false;
        }

        var allowed = access.Only.ToList();
        return await context.Set<Employment>().AnyAsync(
            employment => employment.PersonId == id && !allowed.Contains(employment.CompanyId), cancellationToken);
    }

    public async Task<(IReadOnlyList<HistoryEntry> Items, int Total)> ListHistoryAsync(
        HistoryFilter filter, int skip, int take, CancellationToken cancellationToken)
    {
        var query = context.Set<HistoryRow>().AsQueryable();
        if (filter.CompanyId is { } company)
        {
            var people = context.Set<Employment>().Where(employment => employment.CompanyId == company)
                .Select(employment => (Guid)(object)employment.PersonId);
            query = query.Where(row => row.CompanyId == company
                || (row.RecordType == "person" && people.Contains(row.RecordId)));
        }
        else
        {
            query = query.Where(row => row.EmploymentId == filter.EmploymentId
                || (row.RecordType == "person" && row.RecordId == filter.PersonId));
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(row => row.ChangedAt).ThenBy(row => row.Id).ThenBy(row => row.Field)
            .Skip(skip).Take(take).ToListAsync(cancellationToken);
        return ([.. rows.Select(row => new HistoryEntry(
            row.ChangedAt, row.ChangedBy, row.Source, row.RecordType, row.RecordId, row.CompanyId?.Value,
            row.EmploymentId, row.Operation, row.Field, row.ValueBefore, row.ValueAfter))], total);
    }

    public async Task<IRegistryTransaction> LockCompanyAsync(CompanyId id, CancellationToken cancellationToken)
    {
        var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM registry.companies WHERE id = {id.Value} FOR UPDATE", cancellationToken);
        return new Transaction(transaction);
    }

    private sealed class Transaction(IDbContextTransaction transaction) : IRegistryTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }

    public void Add(Company company) => context.Add(company);

    public void Add(Person person) => context.Add(person);

    public void Add(Employment employment) => context.Add(employment);

    public void Add(IReadOnlyList<FieldChange> changes) => context.AddRange(changes);

    public void Touch(Person person) => context.Entry(person).Property(loaded => loaded.Name).IsModified = true;

    public uint VersionOf(object entity) => (uint)context.Entry(entity).Property("Version").CurrentValue!;

    public async Task<SaveOutcome> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return SaveOutcome.Saved;
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ChangeTracker.Clear();
            return SaveOutcome.Conflict;
        }
        catch (Exception exception) when (IsDeadlock(exception))
        {
            context.ChangeTracker.Clear();
            return SaveOutcome.Conflict;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: Indexes.Cnpj or Indexes.Cpf or Indexes.Employment or Indexes.SalaryMonth
        } postgres)
        {
            context.ChangeTracker.Clear();
            return postgres.ConstraintName switch
            {
                Indexes.Cnpj => SaveOutcome.DuplicateCnpj,
                Indexes.Cpf => SaveOutcome.DuplicateCpf,
                Indexes.Employment => SaveOutcome.DuplicateEmployment,
                _ => SaveOutcome.Conflict
            };
        }
    }

    // O EF embrulha a falha transitória em outra exceção.
    private static bool IsDeadlock(Exception exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected }
        || (exception.InnerException is { } inner && IsDeadlock(inner));
}
