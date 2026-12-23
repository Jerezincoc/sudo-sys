using Microsoft.Extensions.DependencyInjection;
using SudoSys.Identity.Application;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

public sealed class CompositionTests
{
    [Fact]
    public void AuthenticationResolvesWithoutACurrentOffice()
    {
        var services = new ServiceCollection();
        services.AddIdentityPersistence("Host=localhost;Database=unused").AddIdentityAuthentication();
        services.AddScoped<ITenantContext>(_ => new TestTenantContext(null));
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AuthenticationService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<SetupService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<RecoveryService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AccessService>());
    }
}
