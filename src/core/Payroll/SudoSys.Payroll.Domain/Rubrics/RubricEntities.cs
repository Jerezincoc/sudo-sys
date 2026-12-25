using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Rubrics;

/// <summary>Identidade de uma rubrica do Escritório: o código não muda; a definição vive nas versões.</summary>
public sealed partial class Rubric
{
    private Rubric()
    {
    }

    public Guid Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public int Code { get; private init; }

    public static Result<Rubric> Create(OfficeId officeId, int code) =>
        code is < 1 or > MaxCode
            ? Result.Failure<Rubric>(new Error("payroll.rubric.code_invalid", "The code is between 1 and 999999."))
            : Result.Success(new Rubric { Id = Guid.CreateVersion7(), OfficeId = officeId, Code = code });
}

/// <summary>
/// Uma gravação da definição, com a competência em que passa a valer (PD-005). Só se acrescenta: o passado
/// não é sobrescrito, e a própria lista é a trilha de quem mudou o quê.
/// </summary>
public sealed class RubricVersion
{
    private RubricVersion()
    {
        Name = null!;
        FormulaText = null!;
        EffectiveFrom = null!;
    }

    public Guid Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public Guid RubricId { get; private init; }

    public int Revision { get; private init; }

    public Competencia EffectiveFrom { get; private init; }

    public string Name { get; private init; }

    public RubricType Type { get; private init; }

    public RubricInput Input { get; private init; }

    public RubricClass Class { get; private init; }

    public string? Nature { get; private init; }

    public decimal Factor { get; private init; }

    /// <summary>A forma canônica (PD-007).</summary>
    public string FormulaText { get; private init; }

    public int GrammarVersion { get; private init; }

    public bool Inss { get; private init; }

    public bool Irrf { get; private init; }

    public bool Fgts { get; private init; }

    public AverageBasis VacationAverage { get; private init; }

    public Guid AuthorId { get; private init; }

    public DateTimeOffset CreatedAtUtc { get; private init; }

    public static RubricVersion Create(
        Rubric rubric, int revision, Competencia effectiveFrom, RubricDefinition definition, Guid authorId,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(rubric);
        ArgumentNullException.ThrowIfNull(effectiveFrom);
        ArgumentNullException.ThrowIfNull(definition);
        return new RubricVersion
        {
            Id = Guid.CreateVersion7(),
            OfficeId = rubric.OfficeId,
            RubricId = rubric.Id,
            Revision = revision,
            EffectiveFrom = effectiveFrom,
            Name = definition.Name,
            Type = definition.Type,
            Input = definition.Input,
            Class = definition.Class,
            Nature = definition.Nature,
            Factor = definition.Factor,
            FormulaText = definition.Formula.Text,
            GrammarVersion = Formula.GrammarVersion,
            Inss = definition.Inss,
            Irrf = definition.Irrf,
            Fgts = definition.Fgts,
            VacationAverage = definition.VacationAverage,
            AuthorId = authorId,
            CreatedAtUtc = now.ToUniversalTime(),
        };
    }

    /// <summary>A definição gravada passa pela mesma validação de quando entrou.</summary>
    public Result<RubricDefinition> Definition() => Rubric.Define(new RubricData(
        Name, Type, Input, Class, Nature, Factor, FormulaText, Inss, Irrf, Fgts, VacationAverage));

    /// <summary>A versão que vale numa competência: a de vigência mais recente e, nela, a última gravada.</summary>
    public static RubricVersion? InForce(IEnumerable<RubricVersion> versions, Competencia competence) => versions
        .Where(version => version.EffectiveFrom <= competence)
        .OrderByDescending(version => version.EffectiveFrom)
        .ThenByDescending(version => version.Revision)
        .FirstOrDefault();
}
