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

    public static IServiceCollection AddYardOperationsPlatformHealthLookup(this IServiceCollection services)
    {
        services.AddScoped<IPlatformTenantHealthYardLookup, PlatformTenantHealthYardLookup>();
        return services;
    }

    public static IServiceCollection AddYardOperationsDailyWashReport(this IServiceCollection services)
    {
        services.AddScoped<IDailyWashReportRepository, DailyWashReportRepository>();
        services.AddScoped<DailyWashReportApplicationService>();
        return services;
    }
}
