using Microsoft.EntityFrameworkCore;
using Npgsql;
using SudoSys.Payroll.Application;
using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Infrastructure;

internal sealed class RunStore(PayrollDbContext context) : IRunStore
{
    public OfficeId OfficeId => context.RequiredOfficeId;

    public Task<PayrollRun?> FindRunAsync(Guid id, CancellationToken cancellationToken) =>
        context.Set<PayrollRun>().SingleOrDefaultAsync(run => run.Id == id, cancellationToken);

    public Task<PayrollRun?> FindRunAsync(
        CompanyId companyId, Competencia competence, RunKind kind, CancellationToken cancellationToken) =>
        context.Set<PayrollRun>().SingleOrDefaultAsync(
            run => run.CompanyId == companyId && run.Competence == competence && run.Kind == kind,
            cancellationToken);

    public async Task<(IReadOnlyList<PayrollRun> Items, int Total)> ListRunsAsync(
        CompanyId companyId, int skip, int take, CancellationToken cancellationToken)
    {
        var query = context.Set<PayrollRun>().Where(run => run.CompanyId == companyId);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(run => run.Competence).ThenBy(run => run.Kind)
            .Skip(skip).Take(take).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<IReadOnlyList<Movement>> ListMovementsAsync(
        Guid runId, IReadOnlyCollection<Guid> employmentIds, CancellationToken cancellationToken) =>
        await context.Set<Movement>().Include(movement => movement.Entries)
            .Where(movement => movement.RunId == runId && employmentIds.Contains(movement.EmploymentId))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlySet<Guid>> ListRecordedAsync(
        Guid runId, IReadOnlyCollection<Guid> employmentIds, CancellationToken cancellationToken)
    {
        var moved = context.Set<Movement>()
            .Where(movement => movement.RunId == runId && employmentIds.Contains(movement.EmploymentId))
            .Select(movement => movement.EmploymentId);
        var calculated = context.Set<CalculationRow>()
            .Where(calculation => calculation.RunId == runId && employmentIds.Contains(calculation.EmploymentId))
            .Select(calculation => calculation.EmploymentId);
        return (await moved.Union(calculated).ToListAsync(cancellationToken)).ToHashSet();
    }

    public async Task<IReadOnlyDictionary<Guid, int>> EarlierDependentsAsync(
        PayrollRun run, IReadOnlyCollection<Guid> employmentIds, CancellationToken cancellationToken)
    {
        var companyId = run.CompanyId;
        var kind = run.Kind;
        var competence = run.Competence;
        var latest = await context.Set<Movement>()
            .Where(movement => employmentIds.Contains(movement.EmploymentId))
            .Join(
                context.Set<PayrollRun>().Where(earlier =>
                    earlier.CompanyId == companyId && earlier.Kind == kind && earlier.Competence < competence),
                movement => movement.RunId,
                earlier => earlier.Id,
                (movement, earlier) => new { movement.EmploymentId, movement.Dependents, earlier.Competence })
            .GroupBy(row => row.EmploymentId)
            .Select(group => group.OrderByDescending(row => row.Competence).First())
            .ToListAsync(cancellationToken);
        return latest.ToDictionary(row => row.EmploymentId, row => row.Dependents);
    }

    public async Task<(IReadOnlyList<MovementChangeView> Items, int Total)> ListChangesAsync(
        RunScope scope, CompanyId? companyId, Guid? employmentId, int skip, int take,
        CancellationToken cancellationToken)
    {
        var runs = context.Set<PayrollRun>().AsQueryable();
        if (scope.Only is not null)
        {
            var allowed = scope.Only.ToList();
            runs = runs.Where(run => allowed.Contains(run.CompanyId));
        }

        if (companyId is { } company)
        {
            runs = runs.Where(run => run.CompanyId == company);
        }

        var changes = context.Set<MovementChangeRow>().AsQueryable();
        if (employmentId is { } employment)
        {
            changes = changes.Where(change => change.EmploymentId == employment);
        }

        var query = changes.Join(runs, change => change.RunId, run => run.Id, (change, run) => new { change, run });
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(row => row.change.ChangedAtUtc).ThenByDescending(row => row.change.Id)
            .Skip(skip).Take(take).ToListAsync(cancellationToken);
        var ids = rows.Select(row => row.change.Id).ToList();
        var entries = (await context.Set<MovementChangeEntryRow>().AsNoTracking()
            .Where(entry => ids.Contains(entry.ChangeId)).OrderBy(entry => entry.Position)
            .ToListAsync(cancellationToken)).ToLookup(entry => (entry.ChangeId, entry.BeforeChange));
        return ([.. rows.Select(row => row.change.View(row.run, entries))], total);
    }

    public void Add(PayrollRun run) => context.Add(run);

    public void Add(Movement movement) => context.Add(movement);

    public void Add(MovementChange change) => context.Add(MovementChangeRow.From(change));

    public uint VersionOf(object entity) => (uint)context.Entry(entity).Property("Version").CurrentValue!;

    public async Task<RunSaveOutcome> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return RunSaveOutcome.Saved;
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ChangeTracker.Clear();
            return RunSaveOutcome.Conflict;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: RunIndexes.RunScope or RunIndexes.MovementEmployment
        } postgres)
        {
            context.ChangeTracker.Clear();
            return postgres.ConstraintName == RunIndexes.RunScope
                ? RunSaveOutcome.DuplicateRun
                : RunSaveOutcome.Conflict;
        }
    }
}
