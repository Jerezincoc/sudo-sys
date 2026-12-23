using System.Text.RegularExpressions;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain;

/// <summary>CPF com os dois dígitos verificadores (módulo 11), guardado sem pontuação.</summary>
public sealed partial record Cpf
{
    private Cpf(string value) => Value = value;

    public string Value { get; }

    public static Result<Cpf> Create(string? input)
    {
        var text = input?.Trim();
        if (text is null || !Format().IsMatch(text))
        {
            return Invalid();
        }

        var digits = text.Replace(".", string.Empty).Replace("-", string.Empty);
        // Sequências repetidas passam no módulo 11 mas não são CPF.
        if (digits.Distinct().Count() == 1
            || digits[9] != CheckDigit(digits, 9)
            || digits[10] != CheckDigit(digits, 10))
        {
            return Invalid();
        }

        return Result.Success(new Cpf(digits));
    }

    private static char CheckDigit(string digits, int length)
    {
        var sum = 0;
        for (var index = 0; index < length; index++)
        {
            sum += (digits[index] - '0') * (length + 1 - index);
        }

        var remainder = sum % 11;
        return (char)('0' + (remainder < 2 ? 0 : 11 - remainder));
    }

    private static Result<Cpf> Invalid() => Result.Failure<Cpf>(new Error("cpf.invalid", "CPF is not valid."));

    [GeneratedRegex(@"^[0-9]{3}\.?[0-9]{3}\.?[0-9]{3}-?[0-9]{2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Format();
}
