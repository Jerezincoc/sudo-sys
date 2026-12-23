using System.Collections.Immutable;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Infrastructure;

/// <summary>
/// Conjuntos imutáveis gravados como arrays nativos do PostgreSQL. A ordenação deixa o valor gravado
/// estável, e o comparador por conteúdo é o que faz o EF detectar a troca do conjunto.
/// </summary>
internal static class CollectionConversions
{
    public static ValueConverter<ImmutableHashSet<Permission>, string[]> Permissions { get; } = new(
        set => set.Select(permission => permission.Value).Order(StringComparer.Ordinal).ToArray(),
        values => values.Select(value => Permission.Create(value).Value).ToImmutableHashSet());

    public static ValueConverter<ImmutableHashSet<CompanyId>, Guid[]> CompanyIds { get; } = new(
        set => set.Select(id => id.Value).Order().ToArray(),
        values => values.Select(value => CompanyId.From(value).Value).ToImmutableHashSet());

    public static ValueComparer<ImmutableHashSet<T>> SetComparer<T>() => new(
        (left, right) => left!.SetEquals(right!),
        set => set.Aggregate(0, (hash, item) => hash ^ item!.GetHashCode()),
        set => set);
}
