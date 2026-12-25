using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace SudoSys.Api.Adapters;

/// <summary>
/// Adapter da admissão do eSocial (S-2200, evtAdmissao) para a importação de empregados. Lê só o que o
/// cadastro guarda: nome, CPF, admissão, salário mensal e cargo. A assinatura digital não é conferida.
/// Cada evento do arquivo vira uma linha, numerada pela ordem em que aparece.
/// </summary>
public static class EsocialAdmissionXml
{
    private const string AdmissionNamespace = "http://www.esocial.gov.br/schema/evt/evtAdmissao/";

    // Tabela de unidade do salário fixo do leiaute: 5 é "por mês".
    private const string Monthly = "5";

    /// <summary>Um CSV nunca começa por "&lt;".</summary>
    public static bool Looks(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ReadOnlySpan<byte> content = bytes;
        if (content.StartsWith("\uFEFF"u8))
        {
            content = content[3..];
        }

        content = content.TrimStart(" \t\r\n"u8);
        return content.Length > 0 && content[0] == (byte)'<';
    }

    /// <param name="bytes">Um evento, um retorno que os contenha ou vários sob um elemento raiz.</param>
    /// <param name="companyCnpj">CNPJ da empresa que recebe; o evento de outro empregador é recusado.</param>
    public static EmployeeCsvFile Read(byte[] bytes, string companyCnpj)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(companyCnpj);
        if (bytes.Length > EmployeeCsv.MaxBytes)
        {
            return Refused("file_too_large");
        }

        XDocument document;
        try
        {
            // DTD fica proibida (o padrão): sem entidades nem arquivo externo.
            using var reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { XmlResolver = null });
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return Refused("xml_invalid");
        }

        var events = document.Descendants()
            .Where(element => element.Name.LocalName == "evtAdmissao"
                && element.Name.NamespaceName.StartsWith(AdmissionNamespace, StringComparison.Ordinal))
            .ToList();
        if (events.Count == 0)
        {
            return Refused("no_admission");
        }

        if (events.Count > EmployeeCsv.MaxRows)
        {
            return Refused("too_many_rows");
        }

        return new([.. events.Select((element, index) => Row(index + 1, element, companyCnpj))], null);
    }

    private static EmployeeCsvFile Refused(string reason) => new([], new(null, $"employee_import.{reason}"));

    private static EmployeeCsvRow Row(int line, XElement admission, string companyCnpj)
    {
        var errors = new List<ImportError>();
        var employer = Child(admission, "ideEmpregador");
        var registration = Text(employer, "nrInsc");
        // tpInsc 1 é CNPJ; o eSocial aceita só a raiz (8 posições) ou o número completo.
        if (Text(employer, "tpInsc") != "1" || registration.Length is not (8 or 14)
            || !companyCnpj.StartsWith(registration, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(new(null, "employee_import.employer_mismatch"));
        }

        var worker = Child(admission, "trabalhador");
        var link = Child(admission, "vinculo");
        var celetista = Child(Child(link, "infoRegimeTrab"), "infoCeletista");
        var contract = Child(link, "infoContrato");
        var pay = Child(contract, "remuneracao");
        if (celetista is null)
        {
            errors.Add(new(null, "employee_import.not_clt"));
        }

        // O cadastro inicial pode trazer o desligamento; importar como ativo poria o desligado na folha.
        if (Child(link, "desligamento") is not null)
        {
            errors.Add(new(null, "employee_import.terminated"));
        }

        var cpf = Text(worker, "cpfTrab");
        var admissionText = Text(celetista, "dtAdm");
        DateOnly? date = null;
        if (DateOnly.TryParseExact(
                admissionText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var read))
        {
            date = read;
        }
        else if (celetista is not null)
        {
            errors.Add(new("admissao", "employee_import.date_invalid"));
        }

        var salaryText = Text(pay, "vrSalFx");
        decimal? salary = null;
        if (pay is not null && Text(pay, "undSalFixo") != Monthly)
        {
            errors.Add(new("salario", "employee_import.salary_not_monthly"));
        }
        else if (decimal.TryParse(
            salaryText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
        {
            salary = amount;
        }
        else
        {
            errors.Add(new("salario", "employee_import.salary_invalid"));
        }

        return new(
            line, Text(worker, "nmTrab"), cpf, date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? admissionText,
            salary?.ToString("N2", CultureInfo.GetCultureInfo("pt-BR")) ?? salaryText, Text(contract, "nmCargo"),
            cpf, date, salary, errors);
    }

    private static XElement? Child(XElement? parent, string name) => parent?.Element(parent.Name.Namespace + name);

    private static string Text(XElement? parent, string name) => Child(parent, name)?.Value.Trim() ?? string.Empty;
}
