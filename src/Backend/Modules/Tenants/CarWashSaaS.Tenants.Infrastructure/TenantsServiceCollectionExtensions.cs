using CarWashSaaS.Shared.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace CarWashSaaS.Tenants.Infrastructure;

public static class TenantsServiceCollectionExtensions
{
    public static IServiceCollection AddTenantsPlatformHealthLookup(this IServiceCollection services)
    {
        services.AddScoped<IPlatformTenantHealthTenantsLookup, PlatformTenantHealthTenantsLookup>();
        return services;
    }
}
