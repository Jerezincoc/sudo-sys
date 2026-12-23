namespace SudoSys.ArchitectureTests;

public class PayrollDependencyRuleTests
{
    private const string Domain = "SudoSys.Payroll.Domain";

    [Fact]
    public void DomainDaFolhaReferenciaSomenteOSharedKernel() =>
        Assert.Equal(["SudoSys.SharedKernel"], ProjectReferences.Of(Domain));

    [Fact]
    public void DomainDaFolhaNaoUsaPacotesExternos() =>
        Assert.Empty(ProjectReferences.PackagesOf(Domain));
}
