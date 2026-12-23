using System.Globalization;
using System.Text;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain;

internal static class Text
{
    public static Result<string> Required(string? value, int maxLength, string field)
    {
        var text = value?.Trim();
        // Surrogate solto e caracteres de controle quebrariam a gravação ou a exibição.
        if (string.IsNullOrEmpty(text)
            || text.EnumerateRunes().Count() > maxLength
            || text.EnumerateRunes().Any(rune => Rune.GetUnicodeCategory(rune)
                is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
                    or UnicodeCategory.ParagraphSeparator
                || rune == Rune.ReplacementChar))
        {
            return Result.Failure<string>(new Error(
                $"{field}.invalid", $"{field} must have 1 to {maxLength} visible characters."));
        }

        return Result.Success(text);
    }
}
