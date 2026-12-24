using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SudoSys.Identity.Application;

namespace SudoSys.Identity.Infrastructure;

public static class IdentityPersistenceServiceCollectionExtensions
{
    public static IServiceCollection AddIdentityPersistence(
        this IServiceCollection services,
        string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContext<IdentityDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRoleRepository, RoleRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        return services;
    }

    /// <summary>Exige <see cref="AddIdentityPersistence"/>. Não expõe nenhum endpoint.</summary>
    public static IServiceCollection AddIdentityAuthentication(
        this IServiceCollection services,
        AuthenticationOptions? options = null)
    {
        services.AddSingleton(options ?? new AuthenticationOptions());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();
        services.AddScoped<IAuthenticationStoreFactory, AuthenticationStoreFactory>();
        services.AddScoped<AuthenticationService>();
        services.AddScoped<IOfficeDirectory, OfficeDirectory>();
        services.AddScoped<AccessService>();
        services.AddScoped<SetupService>();
        services.AddScoped<RecoveryService>();
        services.AddScoped<UserAdministrationService>();
        return services;
    }
}
