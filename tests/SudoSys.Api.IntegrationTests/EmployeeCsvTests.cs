using System.Text;
using SudoSys.Api.Adapters;

namespace SudoSys.Api.IntegrationTests;

public sealed class EmployeeCsvTests
{
    private const string Header = "nome;cpf;admissao;salario;cargo\r\n";

    private static EmployeeCsvFile Read(string text) => EmployeeCsv.Read(Encoding.UTF8.GetBytes(text));

    private static EmployeeCsvRow Row(string line) => Assert.Single(Read(Header + line).Rows);

    [Fact]
    public void LeUmaLinhaNoFormatoBrasileiro()
    {
        var row = Row("Ana Fictícia;123.456.789-09;05/03/2026;R$ 2.345,67;Auxiliar\r\n");

        Assert.Empty(row.Errors);
        Assert.Equal(2, row.Line);
        Assert.Equal(("Ana Fictícia", "123.456.789-09", "05/03/2026", "R$ 2.345,67", "Auxiliar"),
            (row.Name, row.Cpf, row.Admission, row.Salary, row.JobTitle));
        Assert.Equal(new DateOnly(2026, 3, 5), row.AdmissionDate);
        Assert.Equal(2345.67m, row.BaseSalary);
    }

    [Theory]
    [InlineData("1.234", 1234)]
    [InlineData("1234", 1234)]
    [InlineData("1234,5", 1234.5)]
    [InlineData("1.234.567,89", 1234567.89)]
    public void LeSalarioComMilharEVirgula(string salary, double expected) =>
        Assert.Equal((decimal)expected, Row($"Ana;12345678909;05/03/2026;{salary};Auxiliar").BaseSalary);

    [Theory]
    [InlineData("2345.67")]
    [InlineData("-10,00")]
    [InlineData("1,234.00")]
    [InlineData("10,000")]
    [InlineData("9999999999999999999999999999999")]
    [InlineData("")]
    [InlineData("abc")]
    public void RecusaSalarioAmbiguoOuInvalido(string salary)
    {
        var error = Assert.Single(Row($"Ana;12345678909;05/03/2026;{salary};Auxiliar").Errors);

        Assert.Equal(("salario", "employee_import.salary_invalid"), (error.Column, error.Code));
    }

    [Theory]
    [InlineData("2026-03-05")]
    [InlineData("31/02/2026")]
    [InlineData("05/03/26")]
    [InlineData("")]
    public void ExigeDataNoFormatoDiaMesAno(string date)
    {
        var error = Assert.Single(Row($"Ana;12345678909;{date};1000;Auxiliar").Errors);

        Assert.Equal(("admissao", "employee_import.date_invalid"), (error.Column, error.Code));
    }

    [Theory]
    [InlineData("1234567890", "01234567890")]
    [InlineData("191", "191")]
    [InlineData("000.000.001-91", "000.000.001-91")]
    [InlineData("191002", "00000191002")]
    public void RepoeZerosAEsquerdaDoCpfSoDeNumerosPuros(string typed, string expected) =>
        Assert.Equal(expected, Row($"Ana;{typed};05/03/2026;1000;Auxiliar").FullCpf);

    [Fact]
    public void AceitaVirgulaComoSeparadorEAspas()
    {
        var file = Read("Cargo,Nome,CPF,Admissão,Salário\n\"Auxiliar \"\"B\"\"\",\"Silva, Ana\",12345678909,5/3/2026,\"2.345,67\"\n");

        var row = Assert.Single(file.Rows);
        Assert.Null(file.Error);
        Assert.Equal(("Silva, Ana", "Auxiliar \"B\"", 2345.67m), (row.Name, row.JobTitle, row.BaseSalary));
    }

    [Fact]
    public void LeUtf8ComMarcaEWindows1252()
    {
        const string text = Header + "João Conceição;12345678909;05/03/2026;1000;Serviços";
        CodePagesEncodingProvider.Instance.GetEncoding(1252);

        foreach (var bytes in new[]
        {
            [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)],
            CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes(text)
        })
        {
            var row = Assert.Single(EmployeeCsv.Read(bytes).Rows);
            Assert.Equal(("João Conceição", "Serviços"), (row.Name, row.JobTitle));
        }
    }

    [Theory]
    [InlineData(true, "Jo\u00e3o", new byte[] { 0xE9 })]
    [InlineData(false, "Jo\u00e3o", new byte[] { 0xE9 })]
    [InlineData(true, "Joao", new byte[] { 0xE9 })]
    public void RecusaUtf8ComByteInvalidoEmVezDeRelerComo1252(bool bom, string name, byte[] broken)
    {
        byte[] bytes =
        [
            .. bom ? Encoding.UTF8.GetPreamble() : [], .. Encoding.UTF8.GetBytes(Header + name), .. broken,
            .. ";12345678909;05/03/2026;1000;Auxiliar"u8
        ];

        Assert.Equal("employee_import.encoding_invalid", EmployeeCsv.Read(bytes).Error?.Code);
    }

    [Fact]
    public void IgnoraLinhasEmBrancoEColunasVaziasNoFimContandoALinhaDoArquivo()
    {
        var file = Read(
            "nome;cpf;admissao;salario;cargo;;\r\n\r\n;;;;;;\r\nAna;12345678909;05/03/2026;1000;Auxiliar;;\r\n;;;;;;\r\n");

        var row = Assert.Single(file.Rows);
        Assert.Equal(4, row.Line);
        Assert.Empty(row.Errors);
    }

    [Theory]
    [InlineData("Ana;12345678909;05/03/2026;1000")]
    [InlineData("Ana;12345678909;05/03/2026;1000;Auxiliar;sobra")]
    public void RecusaLinhaComColunasAMaisOuAMenos(string line)
    {
        var error = Assert.Single(Row(line).Errors);

        Assert.Equal((null, "employee_import.columns_mismatch"), (error.Column, error.Code));
    }

    [Theory]
    [InlineData("", "employee_import.empty")]
    [InlineData("nome;cpf;admissao;salario;cargo\n", "employee_import.empty")]
    [InlineData("Ana;12345678909;05/03/2026;1000;Auxiliar\n", "employee_import.header_invalid")]
    [InlineData("nome;cpf;admissao;salario;cargo;setor\nA;1;2;3;4;5\n", "employee_import.header_invalid")]
    [InlineData("nome;cpf;admissao;salario;nome\nA;1;2;3;4\n", "employee_import.header_invalid")]
    [InlineData("PK\u0003\u0004\0\0", "employee_import.not_text")]
    [InlineData("nome;cpf;admissao;salario;cargo\n\"Ana;1;2;3;4\n", "employee_import.quote_unclosed")]
    public void RecusaOArquivoInteiro(string text, string code) => Assert.Equal(code, Read(text).Error?.Code);

    [Fact]
    public void LimitaLinhasETamanho()
    {
        var line = "Ana;12345678909;05/03/2026;1000;Auxiliar\n";

        Assert.Null(Read(Header + string.Concat(Enumerable.Repeat(line, EmployeeCsv.MaxRows))).Error);
        Assert.Equal("employee_import.too_many_rows",
            Read(Header + string.Concat(Enumerable.Repeat(line, EmployeeCsv.MaxRows + 1))).Error?.Code);
        Assert.Equal("employee_import.file_too_large",
            EmployeeCsv.Read(new byte[EmployeeCsv.MaxBytes + 1]).Error?.Code);
    }

    [Fact]
    public void OModeloTemSoOCabecalhoQueOProprioLeitorAceita()
    {
        var bytes = EmployeeCsv.Template();

        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        Assert.Equal("employee_import.empty", EmployeeCsv.Read(bytes).Error?.Code);
        Assert.Empty(EmployeeCsv.Read([.. bytes, .. "Ana;12345678909;05/03/2026;1000;Auxiliar"u8]).Rows[0].Errors);
    }
}
