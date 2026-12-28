using CarWashSaaS.Billing.Infrastructure.Repositories;
using CarWashSaaS.Shared.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace CarWashSaaS.Billing.Infrastructure;

public static class BillingServiceCollectionExtensions
{
    public static IServiceCollection AddBillingPlatformHealthLookup(this IServiceCollection services)
    {
        services.AddScoped<IPlatformTenantHealthBillingLookup, PlatformTenantHealthBillingLookup>();
        return services;
    }
}
