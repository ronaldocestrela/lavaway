using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.YardOperations.Application;
using Microsoft.Extensions.DependencyInjection;

namespace CarWashSaaS.YardOperations.Infrastructure;

public static class YardOperationsServiceCollectionExtensions
{
    public static IServiceCollection AddYardOperationsCommissionSummaryLookup(this IServiceCollection services)
    {
        services.AddScoped<ICommissionSummaryLookup, CommissionSummaryLookupService>();
        return services;
    }
}
