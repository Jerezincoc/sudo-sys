using System.Text;
using SudoSys.Api.Adapters;

namespace SudoSys.Api.IntegrationTests;

// Arquivos fictícios de samples/esocial.
public sealed class EsocialAdmissionTests
{
    private const string Company = "11222333000181";

    internal static string Sample(string name)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "SudoSys.slnx")))
        {
            folder = folder.Parent;
        }

        return File.ReadAllText(Path.Combine(folder!.FullName, "samples", "esocial", name));
    }

    internal static string Admission(int number) => Sample($"S-2200-admissao-matricula-{number}.xml");

    private static EmployeeCsvFile Read(string xml, string company = Company) =>
        EsocialAdmissionXml.Read(Encoding.UTF8.GetBytes(xml), company);

    private static string[] Codes(EmployeeCsvFile file) =>
        [.. file.Rows.SelectMany(row => row.Errors).Select(error => error.Code)];

    [Fact]
    public void LeOsDadosQueOCadastroGuarda()
    {
        var row = Assert.Single(Read(Admission(1)).Rows);

        Assert.Empty(row.Errors);
        Assert.Equal(("Ana Exemplo da Silva", "11144477735", "Auxiliar administrativo"), (row.Name, row.FullCpf, row.JobTitle));
        Assert.Equal((new DateOnly(2026, 2, 2), 2500m), (row.AdmissionDate, row.BaseSalary));
        Assert.Equal(("02/02/2026", "2.500,00"), (row.Admission, row.Salary));
    }

    [Fact]
    public void VariosEventosSobUmaRaizViramLinhasNaOrdem()
    {
        static string Body(int number) => Admission(number)[(Admission(number).IndexOf('\n') + 1)..];

        var file = Read($"<lote>{Body(2)}{Body(1)}</lote>");

        Assert.Equal([(1, "12345678909"), (2, "11144477735")], file.Rows.Select(row => (row.Line, row.FullCpf)));
    }

    [Theory]
    [InlineData("<nrInsc>11222333</nrInsc>", "<nrInsc>99888777</nrInsc>", "employee_import.employer_mismatch")]
    [InlineData("<undSalFixo>5</undSalFixo>", "<undSalFixo>1</undSalFixo>", "employee_import.salary_not_monthly")]
    [InlineData("</vinculo>", "<desligamento><dtDeslig>2026-03-01</dtDeslig></desligamento></vinculo>", "employee_import.terminated")]
    [InlineData("<dtAdm>2026-02-02</dtAdm>", "<dtAdm>02/02/2026</dtAdm>", "employee_import.date_invalid")]
    public void RecusaALinhaQueNaoPodeEntrar(string from, string to, string code) =>
        Assert.Equal([code], Codes(Read(Admission(1).Replace(from, to, StringComparison.Ordinal))));

    [Fact]
    public void RecusaOArquivoSemAdmissaoQuebradoOuComDtd()
    {
        Assert.Equal(
            "employee_import.no_admission", Read(Sample("S-1200-remuneracao-2026-11-matricula-1.xml")).Error?.Code);
        Assert.Equal("employee_import.xml_invalid", Read("<eSocial>").Error?.Code);
        Assert.Equal(
            "employee_import.xml_invalid",
            Read("<!DOCTYPE a [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><a>&x;</a>").Error?.Code);
    }

    [Fact]
    public void SoXmlEReconhecidoComoXml()
    {
        Assert.True(EsocialAdmissionXml.Looks(Encoding.UTF8.GetBytes("\uFEFF\n <a/>")));
        Assert.False(EsocialAdmissionXml.Looks(Encoding.UTF8.GetBytes("nome;cpf")));
    }
}
