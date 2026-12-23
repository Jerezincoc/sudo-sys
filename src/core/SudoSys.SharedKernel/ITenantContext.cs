namespace SudoSys.SharedKernel;

/// <summary>Escritório corrente; nulo faz toda consulta de negócio falhar (OD-012).</summary>
public interface ITenantContext
{
    OfficeId? OfficeId { get; }
}
