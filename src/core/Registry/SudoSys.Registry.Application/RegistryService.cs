using System.Globalization;
using SudoSys.Registry.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Application;

/// <summary>
/// Cadastro de empresas e empregados. A permissão é conferida por quem chama; o alcance por empresa é
/// conferido aqui, e o que está fora dele aparece como inexistente.
/// </summary>
public sealed class RegistryService(IRegistryStore store, TimeProvider time)
{
    public const int MaxPageSize = 200;

    // A virada do mês é a do Brasil, não a do servidor.
    private static readonly TimeZoneInfo Brazil = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public async Task<Result<Page<CompanyView>>> ListCompaniesAsync(
        CompanyAccess access, int page, int pageSize, CancellationToken cancellationToken)
    {
        if (!TrySkip(page, pageSize, out var skip))
        {
            return Result.Failure<Page<CompanyView>>(RegistryErrors.InvalidPage);
        }

        var (items, total) = await store.ListCompaniesAsync(access, skip, pageSize, cancellationToken);
        return Result.Success(new Page<CompanyView>([.. items.Select(View)], total, page, pageSize));
    }

    public async Task<Result<CompanyView>> GetCompanyAsync(
        CompanyAccess access, Guid id, CancellationToken cancellationToken)
    {
        var company = await FindCompanyAsync(access, id, cancellationToken);
        return company is null
            ? Result.Failure<CompanyView>(RegistryErrors.CompanyNotFound)
            : Result.Success(View(company));
    }

    public async Task<Result<CompanyView>> CreateCompanyAsync(
        CompanyAccess access, Guid userId, CompanyData data, CancellationToken cancellationToken)
    {
        // Quem só alcança empresas listadas não alcançaria a que criasse.
        if (access.Only is not null)
        {
            return Result.Failure<CompanyView>(RegistryErrors.ScopeForbidden);
        }

        var cnpj = Cnpj.Create(data.Cnpj);
        if (cnpj.IsFailure)
        {
            return Result.Failure<CompanyView>(cnpj.Error);
        }

        var company = Company.Create(store.OfficeId, data.LegalName, cnpj.Value);
        if (company.IsFailure)
        {
            return Result.Failure<CompanyView>(company.Error);
        }

        store.Add(company.Value);
        Track(null, company.Value.Snapshot(), Author(userId));
        return await SaveAsync(() => View(company.Value), cancellationToken);
    }

    public async Task<Result<CompanyView>> EditCompanyAsync(
        CompanyAccess access, Guid userId, Guid id, CompanyData data, string? version,
        CancellationToken cancellationToken)
    {
        var company = await FindCompanyAsync(access, id, cancellationToken);
        if (company is null)
        {
            return Result.Failure<CompanyView>(RegistryErrors.CompanyNotFound);
        }

        if (version != View(company).Version)
        {
            return Result.Failure<CompanyView>(RegistryErrors.Conflict);
        }

        var cnpj = Cnpj.Create(data.Cnpj);
        if (cnpj.IsFailure)
        {
            return Result.Failure<CompanyView>(cnpj.Error);
        }

        var before = company.Snapshot();
        var changed = company.Change(data.LegalName, cnpj.Value);
        if (changed.IsFailure)
        {
            return Result.Failure<CompanyView>(changed.Error);
        }

        Track(before, company.Snapshot(), Author(userId));
        return await RevealCnpjAsync(
            access, cnpj.Value, await SaveAsync(() => View(company), cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Com <paramref name="competence"/>, só quem foi admitido até o fim dela, com o salário e o cargo dela;
    /// sem ela, todos, com os de hoje.
    /// </summary>
    public async Task<Result<Page<EmployeeView>>> ListEmployeesAsync(
        CompanyAccess access, Guid? companyId, int page, int pageSize, CancellationToken cancellationToken,
        Competencia? competence = null)
    {
        if (!TrySkip(page, pageSize, out var skip))
        {
            return Result.Failure<Page<EmployeeView>>(RegistryErrors.InvalidPage);
        }

        CompanyId? filter = null;
        if (companyId is { } value)
        {
            var company = await FindCompanyAsync(access, value, cancellationToken);
            if (company is null)
            {
                return Result.Failure<Page<EmployeeView>>(RegistryErrors.CompanyNotFound);
            }

            filter = company.Id;
        }

        var admittedUpTo = LastDayOf(competence);
        var (items, total) = await store.ListEmploymentsAsync(
            access, filter, admittedUpTo, skip, pageSize, cancellationToken);
        return Result.Success(new Page<EmployeeView>(
            [.. items.Select(item => View(item.Employment, item.Person, competence))], total, page, pageSize));
    }

    /// <summary>
    /// Todos os vínculos da empresa admitidos até o fim da competência, numa leitura só: paginar em
    /// consultas separadas poderia repetir ou perder alguém admitido no meio.
    /// </summary>
    public async Task<Result<IReadOnlyList<EmployeeView>>> ListAllEmployeesAsync(
        CompanyAccess access, Guid companyId, Competencia competence, CancellationToken cancellationToken)
    {
        var company = await FindCompanyAsync(access, companyId, cancellationToken);
        if (company is null)
        {
            return Result.Failure<IReadOnlyList<EmployeeView>>(RegistryErrors.CompanyNotFound);
        }

        var items = await store.ListAllEmploymentsAsync(
            access, company.Id, LastDayOf(competence), cancellationToken);
        return Result.Success<IReadOnlyList<EmployeeView>>(
            [.. items.Select(item => View(item.Employment, item.Person, competence))]);
    }

    private static DateOnly? LastDayOf(Competencia? competence) => competence is null
        ? null
        : new DateOnly(competence.Year, competence.Month, DateTime.DaysInMonth(competence.Year, competence.Month));

    /// <summary>Um vínculo com a sua empresa; fora do alcance, é como se não existisse.</summary>
    public async Task<Result<EmploymentDetails>> FindEmployeeAsync(
        CompanyAccess access, Guid id, CancellationToken cancellationToken, Competencia? competence = null)
    {
        if (await FindEmploymentAsync(access, id, cancellationToken) is not { } item)
        {
            return Result.Failure<EmploymentDetails>(RegistryErrors.EmployeeNotFound);
        }

        var company = await store.FindCompanyAsync(item.Employment.CompanyId, cancellationToken);
        return company is null
            ? Result.Failure<EmploymentDetails>(RegistryErrors.EmployeeNotFound)
            : Result.Success(new EmploymentDetails(View(item.Employment, item.Person, competence), View(company)));
    }

    /// <summary>Reaproveita a pessoa do Escritório com o mesmo CPF e nome (OD-016).</summary>
    public async Task<Result<EmployeeView>> CreateEmployeeAsync(
        CompanyAccess access, Guid userId, Guid companyId, EmployeeData data, CancellationToken cancellationToken)
    {
        var company = await FindCompanyAsync(access, companyId, cancellationToken);
        if (company is null)
        {
            return Result.Failure<EmployeeView>(RegistryErrors.CompanyNotFound);
        }

        var cpf = Cpf.Create(data.Cpf);
        if (cpf.IsFailure)
        {
            return Result.Failure<EmployeeView>(cpf.Error);
        }

        var existing = await store.FindPersonByCpfAsync(cpf.Value, cancellationToken);
        var hired = await HireAsync(access, Author(userId), company, cpf.Value, existing, data, cancellationToken);
        if (hired.IsFailure)
        {
            return Result.Failure<EmployeeView>(hired.Error);
        }

        var (person, employment) = hired.Value;
        Enroll(person, employment, existing is null, Author(userId));
        return await RevealCpfAsync(
            access, cpf.Value, await SaveAsync(() => View(employment, person), cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// Vários empregados novos numa empresa, pelas regras e trilha do cadastro. Só cria: CPF que já tem
    /// vínculo na empresa é recusado, porque atualizar por importação não está decidido. Grava tudo numa
    /// transação, e só com <paramref name="commit"/> e nenhuma linha recusada.
    /// </summary>
    public async Task<Result<EmployeeImport>> ImportEmployeesAsync(
        CompanyAccess access, Guid userId, Guid companyId, IReadOnlyList<ImportedEmployee> rows, bool commit,
        CancellationToken cancellationToken)
    {
        var company = await FindCompanyAsync(access, companyId, cancellationToken);
        if (company is null)
        {
            return Result.Failure<EmployeeImport>(RegistryErrors.CompanyNotFound);
        }

        // Trava antes de ler quem já é empregado: duas importações juntas não veem o mesmo "ainda não".
        await using var transaction = commit
            ? await store.LockCompanyAsync(company.Id, cancellationToken)
            : null;
        var parsed = rows.Select(row => (row.Line, row.Data, Cpf: Cpf.Create(row.Data.Cpf))).ToList();
        var people = (await store.ListPeopleByCpfAsync(
                [.. parsed.Where(row => row.Cpf.IsSuccess).Select(row => row.Cpf.Value).Distinct()],
                cancellationToken))
            .ToDictionary(person => person.Cpf);
        var employed = await store.ListEmployedAtAsync(
            company.Id, [.. people.Values.Select(person => person.Id)], cancellationToken);

        var author = Author(userId);
        var errors = new List<(int Line, Error Error)>();
        var hired = new List<(Person Person, Employment Employment, bool IsNew)>();
        var seen = new HashSet<Cpf>();
        foreach (var (line, data, cpf) in parsed)
        {
            if (cpf.IsFailure)
            {
                errors.Add((line, cpf.Error));
                continue;
            }

            if (!seen.Add(cpf.Value))
            {
                errors.Add((line, RegistryErrors.RepeatedCpf));
                continue;
            }

            var existing = people.GetValueOrDefault(cpf.Value);
            if (existing is not null && employed.Contains(existing.Id))
            {
                errors.Add((line, RegistryErrors.AlreadyEmployed));
                continue;
            }

            var result = await HireAsync(access, author, company, cpf.Value, existing, data, cancellationToken);
            if (result.IsFailure)
            {
                errors.Add((line, result.Error));
                continue;
            }

            hired.Add((result.Value.Person, result.Value.Employment, existing is null));
        }

        if (transaction is null || errors.Count > 0)
        {
            return Result.Success(new EmployeeImport(errors, 0));
        }

        foreach (var (person, employment, isNew) in hired)
        {
            Enroll(person, employment, isNew, author);
        }

        // Qualquer recusa do banco aqui é corrida com outra gravação; o motivo não é revelado.
        if (await store.SaveAsync(cancellationToken) != SaveOutcome.Saved)
        {
            return Result.Failure<EmployeeImport>(RegistryErrors.ImportConflict);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success(new EmployeeImport(errors, hired.Count));
    }

    // As regras de admissão, comuns ao cadastro e à importação; não grava nada.
    private async Task<Result<(Person Person, Employment Employment)>> HireAsync(
        CompanyAccess access, Authorship author, Company company, Cpf cpf, Person? person, EmployeeData data,
        CancellationToken cancellationToken)
    {
        if (person is null)
        {
            var created = Person.Create(store.OfficeId, data.Name, cpf);
            if (created.IsFailure)
            {
                return Result.Failure<(Person, Employment)>(created.Error);
            }

            person = created.Value;
        }
        else if (!person.IsNamed(data.Name))
        {
            return Result.Failure<(Person, Employment)>(await IsVisibleAsync(access, person, cancellationToken)
                ? RegistryErrors.NameMismatch
                : RegistryErrors.Refused);
        }

        var employment = Employment.Create(
            company, person, data.AdmissionDate, new Money(data.BaseSalary), data.JobTitle, author);
        return employment.IsFailure
            ? Result.Failure<(Person, Employment)>(employment.Error)
            : Result.Success((person, employment.Value));
    }

    private void Enroll(Person person, Employment employment, bool isNew, Authorship author)
    {
        if (isNew)
        {
            store.Add(person);
            Track(null, person.Snapshot(), author);
        }
        else
        {
            // Um vínculo novo muda quem pode alterar a pessoa: uma edição em curso precisa conflitar.
            store.Touch(person);
        }

        store.Add(employment);
        Track(null, employment.Snapshot(), author);
    }

    /// <summary>A empresa do vínculo não muda: transferência não mistura históricos (OD-016).</summary>
    public async Task<Result<EmployeeView>> EditEmployeeAsync(
        CompanyAccess access, Guid userId, Guid id, EmployeeData data, string? version,
        CancellationToken cancellationToken)
    {
        if (await FindEmploymentAsync(access, id, cancellationToken) is not { } item)
        {
            return Result.Failure<EmployeeView>(RegistryErrors.EmployeeNotFound);
        }

        var (employment, person) = item;
        if (version != View(employment, person).Version)
        {
            return Result.Failure<EmployeeView>(RegistryErrors.Conflict);
        }

        var cpf = Cpf.Create(data.Cpf);
        if (cpf.IsFailure)
        {
            return Result.Failure<EmployeeView>(cpf.Error);
        }

        // Dados pessoais valem para todos os vínculos: quem não alcança todos não os altera.
        var changesPerson = !person.IsWrittenAs(data.Name) || cpf.Value != person.Cpf;
        if (changesPerson && await store.IsEmployedOutsideAsync(person.Id, access, cancellationToken))
        {
            return Result.Failure<EmployeeView>(RegistryErrors.ScopeForbidden);
        }

        var (personBefore, employmentBefore) = (person.Snapshot(), employment.Snapshot());
        var personChanged = person.Change(data.Name, cpf.Value);
        if (personChanged.IsFailure)
        {
            return Result.Failure<EmployeeView>(personChanged.Error);
        }

        // Numa recusa daqui em diante nada é gravado: não há SaveAsync.
        var changed = ChangeContract(employment, data, Author(userId));
        if (changed.IsFailure)
        {
            return Result.Failure<EmployeeView>(changed.Error);
        }

        Track(personBefore, person.Snapshot(), Author(userId));
        Track(employmentBefore, employment.Snapshot(), Author(userId));
        return await RevealCpfAsync(
            access, cpf.Value, await SaveAsync(() => View(employment, person), cancellationToken),
            cancellationToken);
    }

    /// <summary>Registra, corrige ou remove o desligamento; o vínculo e a pessoa continuam no cadastro (PD-003).</summary>
    public async Task<Result<EmployeeView>> ChangeTerminationAsync(
        CompanyAccess access, Guid userId, Guid id, TerminationData data, string? version,
        CancellationToken cancellationToken)
    {
        if (await FindEmploymentAsync(access, id, cancellationToken) is not { } item)
        {
            return Result.Failure<EmployeeView>(RegistryErrors.EmployeeNotFound);
        }

        var (employment, person) = item;
        if (version != View(employment, person).Version)
        {
            return Result.Failure<EmployeeView>(RegistryErrors.Conflict);
        }

        var changed = employment.ChangeTermination(data.Date, data.Reason, Author(userId));
        return changed.IsFailure
            ? Result.Failure<EmployeeView>(changed.Error)
            : await SaveAsync(() => View(employment, person), cancellationToken);
    }

    public async Task<Result<LeaveList>> ListLeavesAsync(
        CompanyAccess access, Guid id, CancellationToken cancellationToken) =>
        await FindEmploymentAsync(access, id, cancellationToken) is { } item
            ? Result.Success(Leaves(item.Employment, item.Person))
            : Result.Failure<LeaveList>(RegistryErrors.EmployeeNotFound);

    public Task<Result<LeaveList>> RecordLeaveAsync(
        CompanyAccess access, Guid userId, Guid id, LeaveData data, string? version,
        CancellationToken cancellationToken) =>
        ChangeLeavesAsync(access, id, version, employment =>
        {
            var author = Author(userId);
            var recorded = employment.RecordLeave(data, author);
            if (recorded.IsFailure)
            {
                return Result.Failure(recorded.Error);
            }

            Track(null, recorded.Value.Snapshot(employment.CompanyId), author);
            return Result.Success();
        }, cancellationToken);

    public Task<Result<LeaveList>> ChangeLeaveAsync(
        CompanyAccess access, Guid userId, Guid id, Guid leaveId, LeaveData data, string? version,
        CancellationToken cancellationToken) =>
        ChangeLeavesAsync(access, id, version,
            employment => Audited(userId, employment, leaveId, () => employment.ChangeLeave(leaveId, data)),
            cancellationToken);

    public Task<Result<LeaveList>> CancelLeaveAsync(
        CompanyAccess access, Guid userId, Guid id, Guid leaveId, string? reason, string? version,
        CancellationToken cancellationToken) =>
        ChangeLeavesAsync(access, id, version,
            employment => Audited(userId, employment, leaveId, () => employment.CancelLeave(leaveId, reason)),
            cancellationToken);

    private async Task<Result<LeaveList>> ChangeLeavesAsync(
        CompanyAccess access, Guid id, string? version, Func<Employment, Result> change,
        CancellationToken cancellationToken)
    {
        if (await FindEmploymentAsync(access, id, cancellationToken) is not { } item)
        {
            return Result.Failure<LeaveList>(RegistryErrors.EmployeeNotFound);
        }

        var (employment, person) = item;
        if (version != View(employment, person).Version)
        {
            return Result.Failure<LeaveList>(RegistryErrors.Conflict);
        }

        var changed = change(employment);
        return changed.IsFailure
            ? Result.Failure<LeaveList>(changed.Error)
            : await SaveAsync(() => Leaves(employment, person), cancellationToken);
    }

    private Result Audited(Guid userId, Employment employment, Guid leaveId, Func<Result> change)
    {
        var leave = employment.Leaves.SingleOrDefault(candidate => candidate.Id == leaveId);
        if (leave is null)
        {
            return Result.Failure(RegistryErrors.LeaveNotFound);
        }

        var before = leave.Snapshot(employment.CompanyId);
        var changed = change();
        if (changed.IsSuccess)
        {
            Track(before, leave.Snapshot(employment.CompanyId), Author(userId));
        }

        return changed;
    }

    private LeaveList Leaves(Employment employment, Person person) => new(
        View(employment, person).Version,
        [.. employment.Leaves.OrderByDescending(leave => leave.StartDate).ThenByDescending(leave => leave.CreatedAt)
            .Select(leave => new LeaveView(
                leave.Id, leave.Reason, leave.StartDate, leave.EndDate, leave.Days, leave.AcquisitionStart,
                leave.AcquisitionEnd, leave.SoldDays, leave.Note, leave.CancellationReason))]);

    /// <summary>
    /// Trilha da empresa: dela, dos vínculos nela e dos dados pessoais de quem tem vínculo nela.
    /// </summary>
    public async Task<Result<Page<HistoryEntry>>> GetCompanyHistoryAsync(
        CompanyAccess access, Guid id, int page, int pageSize, CancellationToken cancellationToken)
    {
        var company = await FindCompanyAsync(access, id, cancellationToken);
        return company is null
            ? Result.Failure<Page<HistoryEntry>>(RegistryErrors.CompanyNotFound)
            : await HistoryAsync(new HistoryFilter(company.Id, null, null), page, pageSize, cancellationToken);
    }

    /// <summary>Trilha do vínculo e dos dados pessoais; outros vínculos da pessoa não entram (OD-016).</summary>
    public async Task<Result<Page<HistoryEntry>>> GetEmployeeHistoryAsync(
        CompanyAccess access, Guid id, int page, int pageSize, CancellationToken cancellationToken) =>
        await FindEmploymentAsync(access, id, cancellationToken) is { } item
            ? await HistoryAsync(
                new HistoryFilter(null, item.Employment.Id.Value, item.Person.Id.Value),
                page, pageSize, cancellationToken)
            : Result.Failure<Page<HistoryEntry>>(RegistryErrors.EmployeeNotFound);

    private async Task<Result<Page<HistoryEntry>>> HistoryAsync(
        HistoryFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        if (!TrySkip(page, pageSize, out var skip))
        {
            return Result.Failure<Page<HistoryEntry>>(RegistryErrors.InvalidPage);
        }

        var (items, total) = await store.ListHistoryAsync(filter, skip, pageSize, cancellationToken);
        return Result.Success(new Page<HistoryEntry>(items, total, page, pageSize));
    }

    public async Task<Result<SalaryHistory>> GetSalaryHistoryAsync(
        CompanyAccess access, Guid id, CancellationToken cancellationToken) =>
        await FindEmploymentAsync(access, id, cancellationToken) is { } item
            ? Result.Success(History(item.Employment, item.Person))
            : Result.Failure<SalaryHistory>(RegistryErrors.EmployeeNotFound);

    public async Task<Result<SalaryHistory>> ChangeSalaryAsync(
        CompanyAccess access, Guid userId, Guid id, SalaryChangeData data, string? version,
        CancellationToken cancellationToken)
    {
        if (await FindEmploymentAsync(access, id, cancellationToken) is not { } item)
        {
            return Result.Failure<SalaryHistory>(RegistryErrors.EmployeeNotFound);
        }

        var (employment, person) = item;
        if (version != View(employment, person).Version)
        {
            return Result.Failure<SalaryHistory>(RegistryErrors.Conflict);
        }

        var effectiveFrom = Competencia.Parse(data.EffectiveFrom);
        if (effectiveFrom.IsFailure)
        {
            return Result.Failure<SalaryHistory>(effectiveFrom.Error);
        }

        var changed = employment.ChangeSalary(
            effectiveFrom.Value, new Money(data.BaseSalary), data.JobTitle, data.Reason, Author(userId));
        return changed.IsFailure
            ? Result.Failure<SalaryHistory>(changed.Error)
            : await SaveAsync(() => History(employment, person), cancellationToken);
    }

    /// <summary>
    /// Com vigência informada, a edição registra salário e cargo se diferirem dos vigentes nela. Sem ela,
    /// só se diferirem do que a leitura mostrou, no mês corrente (na admissão, se esta for futura).
    /// </summary>
    private Result ChangeContract(Employment employment, EmployeeData data, Authorship author)
    {
        Competencia? requested = null;
        if (data.EffectiveFrom is not null)
        {
            var parsed = Competencia.Parse(data.EffectiveFrom);
            if (parsed.IsFailure)
            {
                return Result.Failure(parsed.Error);
            }

            requested = parsed.Value;
        }

        var today = CurrentMonth();
        var shown = employment.SalaryAt(today);
        var admitted = employment.ChangeAdmission(data.AdmissionDate, author);
        if (admitted.IsFailure)
        {
            return admitted;
        }

        var admission = employment.AdmissionCompetence;
        // Antes da admissão não há valor vigente a comparar: a mudança de salário recusa a vigência.
        var current = requested is null ? shown : requested < admission ? null : employment.SalaryAt(requested);
        if (current is not null && data.BaseSalary == current.BaseSalary.Amount
            && data.JobTitle?.Trim() == current.JobTitle)
        {
            return admitted;
        }

        return employment.ChangeSalary(
            requested ?? (today < admission ? admission : today),
            new Money(data.BaseSalary), data.JobTitle, null, author);
    }

    private async Task<(Employment Employment, Person Person)?> FindEmploymentAsync(
        CompanyAccess access, Guid id, CancellationToken cancellationToken)
    {
        var employmentId = EmploymentId.From(id);
        var found = employmentId.IsSuccess
            ? await store.FindEmploymentAsync(employmentId.Value, cancellationToken)
            : null;
        return found is { } item && access.Allows(item.Employment.CompanyId) ? item : null;
    }

    // Gravada na mesma transação da mudança: sem uma, não há a outra.
    private void Track(RecordSnapshot? before, RecordSnapshot after, Authorship author) =>
        store.Add(FieldChange.Between(before, after, author));

    private Competencia CurrentMonth()
    {
        var today = TimeZoneInfo.ConvertTime(time.GetUtcNow(), Brazil);
        return Competencia.Create(today.Year, today.Month).Value;
    }

    private Authorship Author(Guid userId) => new(userId, time.GetUtcNow());

    private SalaryHistory History(Employment employment, Person person) => new(
        View(employment, person).Version,
        [.. employment.Salaries.OrderByDescending(record => record.EffectiveFrom).Select(record => new SalaryRecordView(
            record.Id, record.EffectiveFrom.ToString(), record.BaseSalary.Amount, record.JobTitle, record.Reason,
            record.CreatedBy, record.CreatedAt))]);

    // "CNPJ/CPF já em uso" só é dito a quem alcança o registro que o usa.
    private async Task<Result<CompanyView>> RevealCnpjAsync(
        CompanyAccess access, Cnpj cnpj, Result<CompanyView> result, CancellationToken cancellationToken)
    {
        if (access.Only is null || result.Error != RegistryErrors.CnpjInUse)
        {
            return result;
        }

        return await store.FindCompanyIdByCnpjAsync(cnpj, cancellationToken) is { } owner && access.Allows(owner)
            ? result
            : Result.Failure<CompanyView>(RegistryErrors.Refused);
    }

    private async Task<Result<EmployeeView>> RevealCpfAsync(
        CompanyAccess access, Cpf cpf, Result<EmployeeView> result, CancellationToken cancellationToken)
    {
        if (access.Only is null || result.Error != RegistryErrors.CpfInUse)
        {
            return result;
        }

        return await store.FindPersonByCpfAsync(cpf, cancellationToken) is { } owner
            && await IsVisibleAsync(access, owner, cancellationToken)
                ? result
                : Result.Failure<EmployeeView>(RegistryErrors.Refused);
    }

    private async Task<bool> IsVisibleAsync(CompanyAccess access, Person person, CancellationToken cancellationToken) =>
        access.Only is null || await store.IsEmployedWithinAsync(person.Id, access, cancellationToken);

    private async Task<Company?> FindCompanyAsync(CompanyAccess access, Guid id, CancellationToken cancellationToken)
    {
        var companyId = CompanyId.From(id);
        return companyId.IsSuccess && access.Allows(companyId.Value)
            ? await store.FindCompanyAsync(companyId.Value, cancellationToken)
            : null;
    }

    private async Task<Result<T>> SaveAsync<T>(Func<T> view, CancellationToken cancellationToken) =>
        await store.SaveAsync(cancellationToken) switch
        {
            SaveOutcome.Saved => Result.Success(view()),
            SaveOutcome.DuplicateCnpj => Result.Failure<T>(RegistryErrors.CnpjInUse),
            SaveOutcome.DuplicateCpf => Result.Failure<T>(RegistryErrors.CpfInUse),
            SaveOutcome.DuplicateEmployment => Result.Failure<T>(RegistryErrors.EmployeeExists),
            _ => Result.Failure<T>(RegistryErrors.Conflict)
        };

    private static bool TrySkip(int page, int pageSize, out int skip)
    {
        var valid = page >= 1 && pageSize is >= 1 and <= MaxPageSize && page <= int.MaxValue / MaxPageSize;
        skip = valid ? (page - 1) * pageSize : 0;
        return valid;
    }

    private CompanyView View(Company company) => new(
        company.Id.Value,
        company.LegalName,
        company.Cnpj.Value,
        store.VersionOf(company).ToString(CultureInfo.InvariantCulture));

    // A versão inclui a vigência mostrada hoje: virar o mês para outro registro também invalida a leitura.
    private EmployeeView View(Employment employment, Person person, Competencia? competence = null)
    {
        var today = employment.SalaryAt(CurrentMonth());
        var salary = competence is null ? today : employment.SalaryAt(competence);
        return new(
            employment.Id.Value,
            employment.CompanyId.Value,
            person.Id.Value,
            person.Name,
            person.Cpf.Value,
            employment.AdmissionDate,
            salary.BaseSalary.Amount,
            salary.JobTitle,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{store.VersionOf(employment)}-{store.VersionOf(person)}-{today.EffectiveFrom.Year:0000}{today.EffectiveFrom.Month:00}"),
            employment.TerminationDate,
            employment.TerminationReason);
    }
}
