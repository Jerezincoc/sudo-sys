namespace SudoSys.ArchitectureTests;

public class PayrollDependencyRuleTests
{
    private const string Domain = "SudoSys.Payroll.Domain";

    [Fact]
    public void DomainDaFolhaReferenciaSomenteOSharedKernel() =>
        Assert.Equal(["SudoSys.SharedKernel"], ProjectReferences.Of(Domain));

    [Theory]
    [InlineData(Domain)]
    [InlineData("SudoSys.Payroll.Application")]
    public void DomainEApplicationNaoReferenciamPacotesNemAspNet(string projeto)
    {
        Assert.Empty(ProjectReferences.PackagesOf(projeto));
        Assert.Empty(ProjectReferences.FrameworksOf(projeto));
    }

    [Theory]
    [InlineData("SudoSys.Payroll.Application", new[] { "SudoSys.Payroll.Domain", "SudoSys.SharedKernel" })]
    [InlineData("SudoSys.Payroll.Infrastructure", new[] { "SudoSys.Payroll.Application", "SudoSys.Payroll.Domain" })]
    public void ProjetoReferenciaSomenteOPermitido(string projeto, string[] permitidos) =>
        Assert.Empty(ProjectReferences.Of(projeto).Except(permitidos));

    // Só a API compõe Cadastro e Folha: os módulos não se conhecem (OD-013).
    [Theory]
    [InlineData("SudoSys.Registry.Domain", "SudoSys.Payroll")]
    [InlineData("SudoSys.Registry.Application", "SudoSys.Payroll")]
    [InlineData("SudoSys.Registry.Infrastructure", "SudoSys.Payroll")]
    [InlineData("SudoSys.Identity.Domain", "SudoSys.Payroll")]
    [InlineData("SudoSys.Identity.Application", "SudoSys.Payroll")]
    [InlineData("SudoSys.Identity.Infrastructure", "SudoSys.Payroll")]
    [InlineData("SudoSys.Payroll.Domain", "SudoSys.Registry")]
    [InlineData("SudoSys.Payroll.Application", "SudoSys.Registry")]
    public void ModulosNaoSeReferenciam(string projeto, string proibido) =>
        Assert.DoesNotContain(
            ProjectReferences.Of(projeto),
            referencia => referencia.StartsWith(proibido, StringComparison.Ordinal));
}
