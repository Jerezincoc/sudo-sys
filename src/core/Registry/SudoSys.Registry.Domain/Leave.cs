using System.Globalization;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain;

/// <summary>O que se informa de um afastamento; férias são o motivo <see cref="LeaveReasons.Vacation"/>.</summary>
/// <param name="EndDate">Último dia afastado; nulo enquanto não há retorno.</param>
/// <param name="SoldDays">Dias de férias convertidos em abono pecuniário (CLT, art. 143).</param>
public sealed record LeaveData(
    string? Reason, DateOnly StartDate, DateOnly? EndDate, DateOnly? AcquisitionStart, DateOnly? AcquisitionEnd,
    int SoldDays, string? Note);

/// <summary>
/// Férias ou afastamento de um vínculo. Não se apaga (PD-003): o lançamento errado é cancelado, e toda mudança
/// deixa trilha (PD-019).
/// </summary>
public sealed class Leave
{
    public const int MaxNoteLength = 500;

    private Leave()
    {
        Reason = null!;
    }

    public Guid Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public EmploymentId EmploymentId { get; private init; }

    /// <summary>Código da Tabela 18 do eSocial.</summary>
    public string Reason { get; private set; }

    public DateOnly StartDate { get; private set; }

    public DateOnly? EndDate { get; private set; }

    public DateOnly? AcquisitionStart { get; private set; }

    public DateOnly? AcquisitionEnd { get; private set; }

    public int SoldDays { get; private set; }

    public string? Note { get; private set; }

    /// <summary>Preenchido, o lançamento não vale mais.</summary>
    public string? CancellationReason { get; private set; }

    public Guid CreatedBy { get; private init; }

    public DateTimeOffset CreatedAt { get; private init; }

    public bool IsCancelled => CancellationReason is not null;

    public bool IsVacation => Reason == LeaveReasons.Vacation;

    /// <summary>Dias corridos, contando os dois extremos; nulo sem retorno.</summary>
    public int? Days => EndDate is { } end ? end.DayNumber - StartDate.DayNumber + 1 : null;

    internal static Leave Create(Employment employment, LeaveData data, Authorship author)
    {
        var leave = new Leave
        {
            Id = Guid.CreateVersion7(),
            OfficeId = employment.OfficeId,
            EmploymentId = employment.Id,
            CreatedBy = author.UserId,
            CreatedAt = author.At.ToUniversalTime()
        };
        leave.Apply(data);
        return leave;
    }

    internal void Apply(LeaveData data)
    {
        Reason = data.Reason!;
        StartDate = data.StartDate;
        EndDate = data.EndDate;
        AcquisitionStart = data.AcquisitionStart;
        AcquisitionEnd = data.AcquisitionEnd;
        SoldDays = data.SoldDays;
        Note = data.Note;
    }

    internal void Cancel(string reason) => CancellationReason = reason;

    /// <summary>Campos para a trilha; vazio é "não informado".</summary>
    public RecordSnapshot Snapshot(CompanyId companyId) => new(
        OfficeId, RecordType.Leave, Id, companyId,
        [
            ("reason", Reason),
            ("startDate", Text(StartDate)),
            ("endDate", Text(EndDate)),
            ("acquisitionStart", Text(AcquisitionStart)),
            ("acquisitionEnd", Text(AcquisitionEnd)),
            ("soldDays", SoldDays.ToString(CultureInfo.InvariantCulture)),
            ("note", Note ?? ""),
            ("cancellationReason", CancellationReason ?? "")
        ]);

    private static string Text(DateOnly? date) =>
        date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
}
