using System.Globalization;
using System.Text;

namespace SudoSys.Identity.Domain;

internal static class VisibleText
{
    /// <summary>Textos que se leem iguais não podem ser nomes diferentes.</summary>
    public static bool HasInvisibleCharacter(string value)
    {
        for (var index = 0; index < value.Length;)
        {
            // Falha em surrogate solto, que também é recusado.
            if (!Rune.TryGetRuneAt(value, index, out var rune)
                || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                    or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                || IsBlankButNotFormat(rune.Value))
            {
                return true;
            }

            index += rune.Utf16SequenceLength;
        }

        return false;
    }

    // Ignoráveis por padrão no Unicode (e o braille em branco) que não são da categoria Format.
    private static bool IsBlankButNotFormat(int codePoint) => codePoint is
        0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x2800 or 0x3164 or 0xFFA0
        or >= 0x180B and <= 0x180F
        or >= 0xFE00 and <= 0xFE0F
        or >= 0xE0000 and <= 0xE0FFF;
}
