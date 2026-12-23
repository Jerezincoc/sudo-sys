namespace SudoSys.ArchitectureTests;

public class RegistryDependencyRuleTests
{
    [Theory]
    [InlineData("SudoSys.Registry.Domain", new[] { "SudoSys.SharedKernel" })]
    [InlineData("SudoSys.Registry.Application", new[] { "SudoSys.Registry.Domain", "SudoSys.SharedKernel" })]
    [InlineData("SudoSys.Registry.Infrastructure", new[] { "SudoSys.Registry.Application", "SudoSys.Registry.Domain" })]
    public void ProjetoReferenciaSomenteOPermitido(string projeto, string[] permitidos) =>
        Assert.Empty(ProjectReferences.Of(projeto).Except(permitidos));

    [Theory]
    [InlineData("SudoSys.Registry.Domain")]
    [InlineData("SudoSys.Registry.Application")]
    public void DomainEApplicationNaoReferenciamPacotesNemAspNet(string projeto)
    {
        Assert.Empty(ProjectReferences.PackagesOf(projeto));
        Assert.Empty(ProjectReferences.FrameworksOf(projeto));
    }

    [Theory]
    [InlineData("SudoSys.Registry.Domain")]
    [InlineData("SudoSys.Registry.Application")]
    [InlineData("SudoSys.Registry.Infrastructure")]
    public void CadastroNaoReferenciaIdentidadeNemApi(string projeto) =>
        Assert.DoesNotContain(
            ProjectReferences.Of(projeto),
            referencia => referencia.StartsWith("SudoSys.Identity", StringComparison.Ordinal) || referencia == "SudoSys.Api");

    [Theory]
    [InlineData("SudoSys.Identity.Domain")]
    [InlineData("SudoSys.Identity.Application")]
    [InlineData("SudoSys.Identity.Infrastructure")]
    [InlineData("SudoSys.Identity.Contracts")]
    public void IdentidadeNaoReferenciaCadastro(string projeto) =>
        Assert.DoesNotContain(
            ProjectReferences.Of(projeto),
            referencia => referencia.StartsWith("SudoSys.Registry", StringComparison.Ordinal));
}
