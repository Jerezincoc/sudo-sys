using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SudoSys.Payroll.Application;
using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Infrastructure;

internal sealed class CalculationStore(
    PayrollDbContext context, DbContextOptions<PayrollDbContext> options, ITenantContext tenant) : ICalculationStore
{
    public async Task<ICalculationLock?> TryLockAsync(PayrollRun run)
    {
        var transaction = await context.Database.BeginTransactionAsync();
        // O lock é do escopo da OD-002 e cai sozinho com a transação, inclusive se o processo morrer.
        var scope = $"payroll.calculation:{run.OfficeId.Value}:{run.CompanyId.Value}:{run.Competence}:{run.Kind}";
        var locked = await context.Database
            .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtextextended({scope}, 0)) AS \"Value\"")
            .SingleAsync();
        if (!locked)
        {
            await transaction.DisposeAsync();
            return null;
        }

        return new CalculationLock(context, options, tenant, transaction, run.Id);
    }

    public async Task<IReadOnlyDictionary<Guid, StoredCalculation>> CurrentAsync(
        Guid runId, IReadOnlyCollection<Guid> employmentIds, CancellationToken cancellationToken)
    {
        var rows = await context.Set<CalculationRow>().AsNoTracking()
            .Where(row => row.RunId == runId && row.ReplacedAtUtc == null && employmentIds.Contains(row.EmploymentId))
            .ToListAsync(cancellationToken);
        var ids = rows.Select(row => row.Id).ToList();
        var marked = (await context.Set<CalculationCheckRow>().AsNoTracking()
                .Where(check => ids.Contains(check.CalculationId))
                .GroupBy(check => check.CalculationId)
                .Select(group => group.OrderByDescending(check => check.Id).First())
                .ToListAsync(cancellationToken))
            .Where(check => check.Checked).Select(check => check.CalculationId).ToHashSet();
        return rows.ToDictionary(row => row.EmploymentId, row => new StoredCalculation(
            row.Id, row.EmploymentId, row.Fingerprint,
            new CalculationTotals(row.Earnings, row.Deductions, row.Inss, row.Irrf, row.Net, row.Fgts),
            marked.Contains(row.Id)));
    }

    public async Task<CalculationDetail?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await context.Set<CalculationRow>().AsNoTracking()
            .Include(calculation => calculation.Lines).Include(calculation => calculation.Steps)
            .AsSplitQuery()
            .SingleOrDefaultAsync(calculation => calculation.Id == id, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var mark = await context.Set<CalculationCheckRow>().AsNoTracking()
            .Where(check => check.CalculationId == id).OrderByDescending(check => check.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return new CalculationDetail(
            row.Id, row.RunId, row.EmploymentId, CalculationRowFactory.Data(row), row.CreatedBy, row.CreatedAtUtc,
            row.ReplacedAtUtc, mark is null ? null : new CheckMark(mark.Checked, mark.AuthorId, mark.AtUtc));
    }

    public async Task<IReadOnlyDictionary<Guid, CalculationDetail>> FindManyAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var rows = await context.Set<CalculationRow>().AsNoTracking()
            .Include(calculation => calculation.Lines).Include(calculation => calculation.Steps)
            .AsSplitQuery()
            .Where(calculation => ids.Contains(calculation.Id))
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.Id, row => new CalculationDetail(
            row.Id, row.RunId, row.EmploymentId, CalculationRowFactory.Data(row), row.CreatedBy, row.CreatedAtUtc,
            row.ReplacedAtUtc, null));
    }

    public async Task AddCheckAsync(Guid calculationId, CheckMark mark, CancellationToken cancellationToken)
    {
        context.Add(new CalculationCheckRow
        {
            OfficeId = context.RequiredOfficeId,
            CalculationId = calculationId,
            Checked = mark.Checked,
            AuthorId = mark.AuthorId,
            AtUtc = mark.AtUtc.ToUniversalTime()
        });
        await context.SaveChangesAsync(cancellationToken);
    }

    private sealed class CalculationLock(
        PayrollDbContext context, DbContextOptions<PayrollDbContext> options, ITenantContext tenant,
        IDbContextTransaction transaction, Guid runId) : ICalculationLock
    {
        private const string Savepoint = "results";

        public async Task<JobStart> StartAsync(JobRequest request)
        {
            // Outra conexão: o job precisa ficar visível, e sobreviver, antes de o cálculo terminar.
            await using var own = new PayrollDbContext(options, tenant);
            await using var separate = await own.Database.BeginTransactionAsync();
            var run = await own.Set<PayrollRun>().SingleAsync(row => row.Id == runId);

            // Com o lock nas mãos, um job ainda em execução não tem dono.
            var orphans = await own.Set<CalculationJobRow>()
                .Where(job => job.RunId == runId && job.Status == JobStatus.Running).ToListAsync();
            foreach (var orphan in orphans)
            {
                orphan.Status = JobStatus.Interrupted;
                orphan.FinishedAtUtc = request.Now.ToUniversalTime();
                Ensure(run.AbortCalculation(orphan.PreviousState));
            }

            await own.SaveChangesAsync();

            var job = await own.Set<CalculationJobRow>()
                .SingleOrDefaultAsync(row => row.IdempotencyKey == request.IdempotencyKey);
            if (job is not null)
            {
                var same = job.RunId == runId && job.SelectionHash == request.SelectionHash;
                if (!same || job.Status == JobStatus.Succeeded)
                {
                    await separate.CommitAsync();
                    return same
                        ? new JobStart(
                            JobStartOutcome.Replay, job.Id,
                            new JobCounts(job.Calculated, job.Unchanged, job.Blocked, job.OffPayroll))
                        : new JobStart(JobStartOutcome.KeyReused);
                }
            }
            else
            {
                job = new CalculationJobRow
                {
                    Id = Guid.CreateVersion7(),
                    OfficeId = run.OfficeId,
                    RunId = runId,
                    IdempotencyKey = request.IdempotencyKey,
                    SelectionHash = request.SelectionHash
                };
                own.Add(job);
            }

            // Uma chave que falhou ou foi interrompida reaproveita o mesmo job.
            job.Status = JobStatus.Running;
            job.PreviousState = run.State;
            job.RequestedBy = request.UserId;
            job.StartedAtUtc = request.Now.ToUniversalTime();
            job.FinishedAtUtc = null;
            job.ErrorCode = null;
            Ensure(run.BeginCalculation());
            try
            {
                await own.SaveChangesAsync();
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            {
                ConstraintName: CalculationIndexes.JobKey
            })
            {
                return new JobStart(JobStartOutcome.KeyReused);
            }

            await separate.CommitAsync();
            await transaction.CreateSavepointAsync(Savepoint);
            return new JobStart(JobStartOutcome.Started, job.Id);
        }

        public async Task CompleteAsync(
            Guid jobId, IReadOnlyList<(Guid EmploymentId, CalculationData Data)> results, JobCounts counts,
            Guid userId, DateTimeOffset now)
        {
            context.ChangeTracker.Clear();
            var at = now.ToUniversalTime();
            var replaced = results.Select(result => result.EmploymentId).ToList();
            await context.Set<CalculationRow>()
                .Where(row => row.RunId == runId && row.ReplacedAtUtc == null && replaced.Contains(row.EmploymentId))
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.ReplacedAtUtc, at));

            var office = context.RequiredOfficeId;
            context.AddRange(results.Select(result =>
                CalculationRowFactory.From(office, runId, result.EmploymentId, jobId, result.Data, userId, at)));

            var job = await context.Set<CalculationJobRow>().SingleAsync(row => row.Id == jobId);
            job.Status = JobStatus.Succeeded;
            job.FinishedAtUtc = at;
            (job.Calculated, job.Unchanged, job.Blocked, job.OffPayroll) =
                (counts.Calculated, counts.Unchanged, counts.Blocked, counts.OffPayroll);
            var run = await context.Set<PayrollRun>().SingleAsync(row => row.Id == runId);
            Ensure(run.CompleteCalculation());
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        public async Task FailAsync(Guid jobId, string errorCode, DateTimeOffset now)
        {
            await transaction.RollbackToSavepointAsync(Savepoint);
            context.ChangeTracker.Clear();
            var job = await context.Set<CalculationJobRow>().SingleAsync(row => row.Id == jobId);
            job.Status = JobStatus.Failed;
            job.FinishedAtUtc = now.ToUniversalTime();
            job.ErrorCode = errorCode;
            var run = await context.Set<PayrollRun>().SingleAsync(row => row.Id == runId);
            Ensure(run.AbortCalculation(job.PreviousState));
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        public ValueTask DisposeAsync() => transaction.DisposeAsync();

        private static void Ensure(Result transition)
        {
            if (transition.IsFailure)
            {
                throw new InvalidOperationException(transition.Error.Message);
            }
        }
    }
}
