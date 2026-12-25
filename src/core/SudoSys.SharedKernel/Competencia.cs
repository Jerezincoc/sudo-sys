using System.Globalization;

namespace SudoSys.SharedKernel;

/// <summary>Mês de referência, separado de datas e timestamps (OD-014).</summary>
public sealed record Competencia : IComparable<Competencia>
{
    private Competencia(int year, int month)
    {
        Year = year;
        Month = month;
    }

    public int Year { get; }

    public int Month { get; }

    public static Result<Competencia> Create(int year, int month) =>
        year is >= 1 and <= 9999 && month is >= 1 and <= 12
            ? Result.Success(new Competencia(year, month))
            : Invalid();

    /// <summary>Aceita somente o formato MM/AAAA.</summary>
    public static Result<Competencia> Parse(string? text) =>
        text is { Length: 7 } && text[2] == '/'
        && int.TryParse(text.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var month)
        && int.TryParse(text.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            ? Create(year, month)
            : Invalid();

    public Competencia Next() => Shift(1);

    /// <summary>Falso só para 01/0001, a primeira que existe.</summary>
    public bool HasPrevious => Year > 1 || Month > 1;

    public Competencia Previous() => Shift(-1);

    public int CompareTo(Competencia? other) =>
        other is null ? 1 : (Year, Month).CompareTo((other.Year, other.Month));

    public static bool operator <(Competencia? left, Competencia? right) =>
        Comparer<Competencia>.Default.Compare(left, right) < 0;

    public static bool operator <=(Competencia? left, Competencia? right) =>
        Comparer<Competencia>.Default.Compare(left, right) <= 0;

    public static bool operator >(Competencia? left, Competencia? right) =>
        Comparer<Competencia>.Default.Compare(left, right) > 0;

    public static bool operator >=(Competencia? left, Competencia? right) =>
        Comparer<Competencia>.Default.Compare(left, right) >= 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Month:00}/{Year:0000}");

    private Competencia Shift(int months)
    {
        var index = (Year * 12) + Month - 1 + months;
        var shifted = Create(index / 12, (index % 12) + 1);
        return shifted.IsSuccess
            ? shifted.Value
            : throw new InvalidOperationException("Competencia is outside the supported range.");
    }

    private static Result<Competencia> Invalid() => Result.Failure<Competencia>(
        new Error("competencia.invalid", "Competencia must be a valid month in the MM/AAAA format."));
}
