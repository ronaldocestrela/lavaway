using CarWashSaaS.Shared.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace CarWashSaaS.WhatsApp.Infrastructure;

public static class WhatsAppServiceCollectionExtensions
{
    public static IServiceCollection AddWhatsAppPlatformHealthLookup(this IServiceCollection services)
    {
        services.AddScoped<IPlatformTenantHealthWhatsAppLookup, PlatformTenantHealthWhatsAppLookup>();
        return services;
    }
}
