using SudoSys.Registry.Domain;

namespace SudoSys.Registry.Domain.Tests;

// Todos os números são fictícios (exemplos didáticos ou o exemplo oficial), nunca de pessoas ou empresas reais.
public sealed class DocumentTests
{
    [Theory]
    [InlineData("12345678909", "12345678909")]
    [InlineData("111.444.777-35", "11144477735")]
    [InlineData(" 111.444.777-35 ", "11144477735")]
    public void CpfValidoEhGuardadoSemPontuacao(string input, string expected) =>
        Assert.Equal(expected, Cpf.Create(input).Value.Value);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345678900")]
    [InlineData("11144477736")]
    [InlineData("11111111111")]
    [InlineData("00000000000")]
    [InlineData("1234567890")]
    [InlineData("123456789090")]
    [InlineData("123a456.789-09")]
    [InlineData("123-456.789-09")]
    [InlineData("１２３４５６７８９０９")]
    public void CpfInvalidoEhRecusado(string? input) => Assert.True(Cpf.Create(input).IsFailure);

    /// <summary>
    /// CNPJ alfanumérico, vigente para novas inscrições a partir de julho de 2026 (IN RFB 2.119/2022,
    /// alterada pela IN RFB 2.229/2024). Cálculo: valor de cada caractere = código ASCII − 48; pesos de
    /// 2 a 9 da direita para a esquerda, reiniciando; módulo 11; resto 0 ou 1 dá DV 0, senão 11 − resto.
    /// O exemplo 12.ABC.345/01DE-35 é o do documento do Serpro:
    /// https://serpro.gov.br/menu/noticias/videos/calculodvcnpjalfanaumerico.pdf
    /// Confirmado também em
    /// https://www.gov.br/receitafederal/pt-br/centrais-de-conteudo/publicacoes/perguntas-e-respostas/cnpj/cnpj-alfanumerico.pdf
    /// </summary>
    [Theory]
    [InlineData("12.ABC.345/01DE-35", "12ABC34501DE35")]
    [InlineData("12abc34501de35", "12ABC34501DE35")]
    [InlineData("11.222.333/0001-81", "11222333000181")]
    public void CnpjNumericoEAlfanumericoSaoAceitos(string input, string expected) =>
        Assert.Equal(expected, Cnpj.Create(input).Value.Value);

    /// <summary>Restos 0 e 1 do módulo 11 resultam em DV 0 (mesma fonte).</summary>
    [Fact]
    public void RestoZeroOuUmDaDigitoZero() => Assert.True(Cnpj.Create("00000000000191").IsSuccess);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12ABC34501DE36")]
    [InlineData("12ABC34501DE45")]
    [InlineData("12ABD34501DE35")]
    [InlineData("12ABC34501DEAB")]
    [InlineData("11222333000180")]
    [InlineData("00000000000000")]
    [InlineData("1222333000181")]
    [InlineData("12ÁBC34501DE35")]
    [InlineData("12ABC34501DE35\n1")]
    public void CnpjInvalidoEhRecusado(string? input) => Assert.True(Cnpj.Create(input).IsFailure);
}
