using SudoSys.Identity.Domain;

namespace SudoSys.ArchitectureTests;

public class PermissionLabelTests
{
    /// <summary>Sem nome na tela de perfis, quem concede a permissão vê só o código dela.</summary>
    [Fact]
    public void TodaPermissaoTemNomeNaTelaDePerfis()
    {
        var labels = File.ReadAllText(Path.Combine(
            ProjectReferences.Root(), "src", "ui", "src", "i18n", "pt-BR.users.ts"));

        Assert.All(PermissionCatalog.All, permission =>
            Assert.Contains($"'{permission.Value}': '", labels, StringComparison.Ordinal));
    }
}
