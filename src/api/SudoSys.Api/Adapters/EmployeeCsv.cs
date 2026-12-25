using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SudoSys.Api.Adapters;

/// <summary>Problema de um campo; <see cref="Column"/> nula quando é da linha inteira.</summary>
public sealed record ImportError(string? Column, string Code, string? Message = null);

/// <summary>Uma linha do arquivo: o texto como veio e o que deu para ler dele.</summary>
public sealed record EmployeeCsvRow(
    int Line, string Name, string Cpf, string Admission, string Salary, string JobTitle, string FullCpf,
    DateOnly? AdmissionDate, decimal? BaseSalary, IReadOnlyList<ImportError> Errors);

/// <summary><see cref="Error"/> recusa o arquivo inteiro.</summary>
public sealed record EmployeeCsvFile(IReadOnlyList<EmployeeCsvRow> Rows, ImportError? Error);

/// <summary>
/// Adapter do arquivo de importação de empregados (OD-018): o formato, versão 1, só é conhecido aqui. Não
/// valida regra de cadastro, só transforma texto em valores.
/// </summary>
public static partial class EmployeeCsv
{
    public const int MaxBytes = 256 * 1024;
    public const int MaxRows = 1000;
    public const string TemplateName = "modelo-empregados-v1.csv";

    private static readonly string[] Columns = ["nome", "cpf", "admissao", "salario", "cargo"];

    /// <summary>Só o cabeçalho, com BOM e ";" para o Excel em português abrir com os acentos certos.</summary>
    public static byte[] Template() =>
        [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(string.Join(';', Columns) + "\r\n")];

    /// <summary>Coluna do arquivo a que um erro de cadastro se refere.</summary>
    public static string? ColumnOf(string code) => code switch
    {
        "cpf.invalid" or "person.cpf_in_use" or "employee_import.duplicate_cpf"
            or "employee_import.already_employed" => "cpf",
        "person.name.invalid" or "person.name_mismatch" => "nome",
        "employment.admission_date.invalid" => "admissao",
        "employment.base_salary.invalid" => "salario",
        "employment.job_title.invalid" => "cargo",
        _ => null
    };

    public static EmployeeCsvFile Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length > MaxBytes)
        {
            return Refused("file_too_large");
        }

        if (Decode(bytes) is not { } text)
        {
            return Refused("encoding_invalid");
        }

        // Planilha (.xlsx) ou "texto Unicode" do Excel têm bytes zero.
        if (text.Contains('\0', StringComparison.Ordinal))
        {
            return Refused("not_text");
        }

        var header = text.AsSpan().TrimStart("\r\n");
        var end = header.IndexOfAny('\r', '\n');
        header = end < 0 ? header : header[..end];
        var separator = header.Count(';') >= header.Count(',') ? ';' : ',';
        if (Split(text, separator) is not { } records)
        {
            return Refused("quote_unclosed");
        }

        if (records.Count == 0)
        {
            return Refused("empty");
        }

        var names = records[0].Fields.Select(Normalize).ToList();
        while (names.Count > 0 && names[^1].Length == 0)
        {
            names.RemoveAt(names.Count - 1);
        }

        // Coluna desconhecida ou repetida recusa o arquivo: nada é ignorado em silêncio.
        if (names.Count != Columns.Length || Columns.Any(column => !names.Contains(column)))
        {
            return Refused("header_invalid");
        }

        if (records.Count == 1)
        {
            return Refused("empty");
        }

        if (records.Count - 1 > MaxRows)
        {
            return Refused("too_many_rows");
        }

        var positions = Columns.Select(column => names.IndexOf(column)).ToArray();
        return new([.. records.Skip(1).Select(record => Row(record.Line, record.Fields, positions))], null);
    }

    private static EmployeeCsvFile Refused(string reason) => new([], new(null, $"employee_import.{reason}"));

    // Nulo quando é UTF-8 estragado: relido como 1252, "João" seria gravado "JoÃ£o".
    private static string? Decode(byte[] bytes)
    {
        ReadOnlySpan<byte> content = bytes;
        var marked = content.StartsWith(Encoding.UTF8.Preamble);
        if (marked)
        {
            content = content[Encoding.UTF8.Preamble.Length..];
        }

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content);
        }
        catch (DecoderFallbackException)
        {
            // Com BOM ou com algum acento válido em UTF-8, o arquivo não é 1252.
            var lenient = Encoding.UTF8.GetString(content);
            return marked || lenient.Any(letter => letter > '\u007F' && letter != '\uFFFD')
                ? null
                // O "CSV" comum do Excel no Windows.
                : CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(content);
        }
    }

    // Aspas como no RFC 4180. Linhas sem nada escrito são descartadas; a numeração é a do arquivo.
    private static List<(int Line, List<string> Fields)>? Split(string text, char separator)
    {
        var records = new List<(int, List<string>)>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var line = 1;
        var start = 1;
        for (var index = 0; index <= text.Length; index++)
        {
            var current = index < text.Length ? text[index] : '\n';
            if (current == '\r')
            {
                if (index + 1 < text.Length && text[index + 1] == '\n')
                {
                    continue;
                }

                current = '\n';
            }

            if (quoted && index < text.Length)
            {
                if (current == '"' && index + 1 < text.Length && text[index + 1] == '"')
                {
                    field.Append('"');
                    index++;
                }
                else if (current == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(current);
                    line += current == '\n' ? 1 : 0;
                }
            }
            else if (quoted)
            {
                return null;
            }
            else if (current == '"' && field.Length == 0)
            {
                quoted = true;
            }
            else if (current == separator || current == '\n')
            {
                fields.Add(field.ToString().Trim());
                field.Clear();
                if (current != '\n')
                {
                    continue;
                }

                if (fields.Any(value => value.Length > 0))
                {
                    records.Add((start, fields));
                }

                fields = [];
                start = ++line;
            }
            else
            {
                field.Append(current);
            }
        }

        return records;
    }

    // "Admissão" e "SALÁRIO" são os mesmos nomes de coluna.
    private static string Normalize(string name) => string.Concat(name.Normalize(NormalizationForm.FormD)
        .Where(letter => CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark))
        .ToLowerInvariant();

    private static EmployeeCsvRow Row(int line, List<string> fields, int[] positions)
    {
        var values = positions.Select(position => position < fields.Count ? fields[position] : string.Empty).ToArray();
        var (name, cpf, admission, salary, jobTitle) = (values[0], values[1], values[2], values[3], values[4]);
        var errors = new List<ImportError>();
        DateOnly? date = null;
        decimal? amount = null;
        if (fields.Count < positions.Length || fields.Skip(positions.Length).Any(value => value.Length > 0))
        {
            errors.Add(new(null, "employee_import.columns_mismatch"));
        }
        else
        {
            if (DateOnly.TryParseExact(admission, "d/M/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var read))
            {
                date = read;
            }
            else
            {
                errors.Add(new("admissao", "employee_import.date_invalid"));
            }

            amount = Money(salary);
            if (amount is null)
            {
                errors.Add(new("salario", "employee_import.salary_invalid"));
            }
        }

        // O Excel come os zeros à esquerda quando trata o CPF como número; os dígitos verificadores conferem.
        var fullCpf = cpf.Length is >= 6 and < 11 && cpf.All(char.IsAsciiDigit) ? cpf.PadLeft(11, '0') : cpf;
        return new(line, name, cpf, admission, salary, jobTitle, fullCpf, date, amount, errors);
    }

    // Mesma leitura da tela: "1.234" é mil duzentos e trinta e quatro; "1234.56" é ambíguo e recusado.
    private static decimal? Money(string input)
    {
        var text = input.StartsWith("R$", StringComparison.Ordinal) ? input[2..].Trim() : input;
        return MoneyFormat().IsMatch(text)
            && decimal.TryParse(
                text.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.'),
                NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    [GeneratedRegex(@"^([0-9]{1,3}(\.[0-9]{3})+|[0-9]+)(,[0-9]{1,2})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex MoneyFormat();
}
