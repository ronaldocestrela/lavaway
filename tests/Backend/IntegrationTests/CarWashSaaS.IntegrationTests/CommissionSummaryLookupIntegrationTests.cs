using CarWashSaaS.Shared.Configuration;
using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.Tenants.Domain;
using CarWashSaaS.Tenants.Infrastructure;
using CarWashSaaS.YardOperations.Application;
using CarWashSaaS.YardOperations.Domain;
using CarWashSaaS.YardOperations.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarWashSaaS.IntegrationTests;

public sealed class YardOperationsCommissionDiTests
{
    [Fact]
    public void AddYardOperationsCommissionSummaryLookup_ShouldRegisterICommissionSummaryLookup()
    {
        var services = new ServiceCollection();
        services.AddYardOperationsCommissionSummaryLookup();

        var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(ICommissionSummaryLookup));

        Assert.NotNull(descriptor);
        Assert.Equal(ServiceLifetime.Scoped, descriptor!.Lifetime);
        Assert.Equal(typeof(CommissionSummaryLookupService), descriptor.ImplementationType);
    }
}

[Collection(SqlServerFixture.CollectionName)]
public sealed class CommissionSummaryLookupIntegrationTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task GetPeriodSummaryAsync_ShouldCalculateCommissionsAndIsolateTenants()
    {
        var tenantA = await CreateTenantAsync("Commission Summary Tenant A");
        var tenantB = await CreateTenantAsync("Commission Summary Tenant B");

        await SeedCommissionDataAsync(tenantA, "Lavador", "Lavagem Detalhada", 15m, 200m,
            new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.Zero));
        await SeedCommissionDataAsync(tenantB, "Lavador", "Lavagem Detalhada", 50m, 500m,
            new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.Zero));

        await using var readContextA = CreateYardContext(tenantA);
        var lookupA = CreateLookup(readContextA);

        var resultA = await lookupA.GetPeriodSummaryAsync(tenantA, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        Assert.True(resultA.IsSuccess);
        Assert.Equal(30m, resultA.Value!.TotalCommission);
        Assert.Equal(1, resultA.Value.ServicesCount);
        Assert.Empty(readContextA.ChangeTracker.Entries());

        // Cross-tenant attempt using Tenant A's DbContext for Tenant B must return empty/zero
        var crossTenantResult = await lookupA.GetPeriodSummaryAsync(tenantB, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        Assert.True(crossTenantResult.IsSuccess);
        Assert.Equal(0m, crossTenantResult.Value!.TotalCommission);
        Assert.Equal(0, crossTenantResult.Value.ServicesCount);
    }

    private async Task SeedCommissionDataAsync(
        Guid tenantId,
        string roleName,
        string serviceName,
        decimal percentage,
        decimal servicePrice,
        DateTimeOffset paidAtUtc)
    {
        await using var context = CreateYardContext(tenantId);

        var customer = Customer.Create(tenantId, $"Cliente {tenantId:N}"[..20], "11988887777").Value!;
        var vehicle = Vehicle.Create(tenantId, customer.Id, "ABC1D23", VehicleSize.HatchSedan).Value!;
        var operatorMember = TeamMember.Create(tenantId, "Operador Teste", roleName, $"op-{tenantId:N}@loja.com").Value!;
        var rule = CommissionRule.Create(tenantId, serviceName, roleName, percentage).Value!;
        var item = WorkOrderItem.Create(tenantId, Guid.NewGuid(), serviceName, servicePrice, 40, 1).Value!;
        var order = WorkOrder.Create(tenantId, customer.Id, vehicle.Id, [item]).Value!;
        order.ChangeStatus(WorkOrderStatus.InWashing, operatorMember.Id, operatorMember.FullName);
        order.MarkPaymentConfirmed(order.TotalAmount, "Pix", paidAtUtc, "PIX-TEST");

        context.Customers.Add(customer);
        context.Vehicles.Add(vehicle);
        context.TeamMembers.Add(operatorMember);
        context.CommissionRules.Add(rule);
        context.WorkOrders.Add(order);
        await context.SaveChangesAsync();
    }

    private static CommissionSummaryLookupService CreateLookup(YardOperationsDbContext context) =>
        new(
            new WorkOrderRepository(context),
            new TeamMemberRepository(context),
            new CommissionRuleRepository(context));

    private YardOperationsDbContext CreateYardContext(Guid tenantId)
    {
        var accessor = new CurrentTenantAccessor();
        accessor.SetTenant(tenantId);
        return new YardOperationsDbContext(fixture.CreateYardOperationsOptions(), accessor);
    }

    private async Task<Guid> CreateTenantAsync(string name)
    {
        await using var tenantsDb = new TenantsDbContext(fixture.CreateTenantsOptions(), new CurrentTenantAccessor());
        var tenant = Tenant.Create(name).Value!;
        tenantsDb.Tenants.Add(tenant);
        await tenantsDb.SaveChangesAsync();
        return tenant.Id;
    }
}
