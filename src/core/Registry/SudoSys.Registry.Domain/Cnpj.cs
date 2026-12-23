using System.Text.RegularExpressions;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain;

/// <summary>
/// CNPJ numérico ou alfanumérico (IN RFB 2.119/2022, alterada pela 2.229/2024): 12 posições de 0-9 e
/// A-Z e dois dígitos verificadores numéricos. Cada caractere vale o código ASCII menos 48.
/// </summary>
public sealed partial record Cnpj
{
    private Cnpj(string value) => Value = value;

    public string Value { get; }

    public static Result<Cnpj> Create(string? input)
    {
        // Invariante: nenhuma letra fora de A-Z vira A-Z, e o formato recusa o resto.
        var text = input?.Trim().ToUpperInvariant();
        if (text is null || !Format().IsMatch(text))
        {
            return Invalid();
        }

        var value = text.Replace(".", string.Empty).Replace("/", string.Empty).Replace("-", string.Empty);
        if (value.Distinct().Count() == 1
            || value[12] != CheckDigit(value, 12)
            || value[13] != CheckDigit(value, 13))
        {
            return Invalid();
        }

        return Result.Success(new Cnpj(value));
    }

    // Pesos 2 a 9 da direita para a esquerda, reiniciando.
    private static char CheckDigit(string value, int length)
    {
        var sum = 0;
        for (var index = 0; index < length; index++)
        {
            sum += (value[index] - '0') * (2 + ((length - 1 - index) % 8));
        }

        var remainder = sum % 11;
        return (char)('0' + (remainder < 2 ? 0 : 11 - remainder));
    }

    private static Result<Cnpj> Invalid() => Result.Failure<Cnpj>(new Error("cnpj.invalid", "CNPJ is not valid."));

    [GeneratedRegex(
        @"^[0-9A-Z]{2}\.?[0-9A-Z]{3}\.?[0-9A-Z]{3}/?[0-9A-Z]{4}-?[0-9]{2}\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Format();
}
