using CarWashSaaS.Billing.Domain;
using CarWashSaaS.Billing.Infrastructure;
using CarWashSaaS.Billing.Infrastructure.Repositories;
using CarWashSaaS.Shared.Configuration;
using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.Tenants.Domain;
using CarWashSaaS.Tenants.Infrastructure;
using CarWashSaaS.WhatsApp.Domain;
using CarWashSaaS.WhatsApp.Infrastructure;
using CarWashSaaS.YardOperations.Domain;
using CarWashSaaS.YardOperations.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CarWashSaaS.IntegrationTests;

public sealed class PlatformTenantHealthDiTests
{
    [Fact]
    public void PlatformHealthLookupExtensions_Should_Register_All_Four_Lookups_As_Scoped()
    {
        var services = new ServiceCollection();

        services.AddTenantsPlatformHealthLookup();
        services.AddBillingPlatformHealthLookup();
        services.AddYardOperationsPlatformHealthLookup();
        services.AddWhatsAppPlatformHealthLookup();

        AssertRegisteredScoped<IPlatformTenantHealthTenantsLookup, PlatformTenantHealthTenantsLookup>(services);
        AssertRegisteredScoped<IPlatformTenantHealthBillingLookup, PlatformTenantHealthBillingLookup>(services);
        AssertRegisteredScoped<IPlatformTenantHealthYardLookup, PlatformTenantHealthYardLookup>(services);
        AssertRegisteredScoped<IPlatformTenantHealthWhatsAppLookup, PlatformTenantHealthWhatsAppLookup>(services);
    }

    private static void AssertRegisteredScoped<TService, TImplementation>(IServiceCollection services)
    {
        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(TService));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(TImplementation), descriptor.ImplementationType);
    }
}

[Collection(SqlServerFixture.CollectionName)]
public sealed class PlatformTenantHealthLookupsIntegrationTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task All_Four_Batch_Lookups_Should_Aggregate_By_TenantId_With_AsNoTracking()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var todayBrazil = BrazilTime.Today;

        // 1. Seed Tenants
        var accessor = new CurrentTenantAccessor();
        await using (var tenantsDb = new TenantsDbContext(fixture.CreateTenantsOptions(), accessor))
        {
            await tenantsDb.Tenants.AddAsync(Tenant.Create(tenantA, $"Lava A {tenantA:N}", TenantStatus.Active).Value!);
            await tenantsDb.Tenants.AddAsync(Tenant.Create(tenantB, $"Lava B {tenantB:N}", TenantStatus.Trial).Value!);
            await tenantsDb.SaveChangesAsync();
        }

        // 2. Seed Billing Subscriptions
        var plan = SaasPlan.Create(
            SaasPlanTier.Pro,
            "Pro",
            "Plano Pro",
            199.90m,
            1000,
            500,
            hasCustomerSubscriptions: true,
            hasLoyalty: true,
            hasCommissions: true,
            hasAiChatbot: false,
            maxTeamMembers: 10).Value!;
        var accessorA = new CurrentTenantAccessor();
        accessorA.SetTenant(tenantA);
        await using (var billingDbA = new BillingDbContext(fixture.CreateBillingOptions(), accessorA))
        {
            var subA = TenantSaasSubscription.CreateActive(tenantA, plan, "cus_a", "sub_a").Value!;
            await billingDbA.TenantSaasSubscriptions.AddAsync(subA);
            await billingDbA.SaveChangesAsync();
        }

        var accessorB = new CurrentTenantAccessor();
        accessorB.SetTenant(tenantB);
        await using (var billingDbB = new BillingDbContext(fixture.CreateBillingOptions(), accessorB))
        {
            var subB = TenantSaasSubscription.CreateTrial(tenantB, DateTimeOffset.UtcNow.AddDays(2), SaasPlanTier.Pro).Value!;
            await billingDbB.TenantSaasSubscriptions.AddAsync(subB);
            await billingDbB.SaveChangesAsync();
        }

        // 3. Seed YardOperations WorkOrders
        await using (var yardDbA = new YardOperationsDbContext(fixture.CreateYardOperationsOptions(), accessorA))
        {
            var customerA = Customer.Create(tenantA, "Cliente Health A", "11999990001").Value!;
            var vehicleA = Vehicle.Create(tenantA, customerA.Id, "HLT1A01", VehicleSize.HatchSedan).Value!;
            await yardDbA.Customers.AddAsync(customerA);
            await yardDbA.Vehicles.AddAsync(vehicleA);
            await yardDbA.SaveChangesAsync();

            var item1 = WorkOrderItem.Create(tenantA, Guid.NewGuid(), "Lavagem Completa", 100m, 45).Value!;
            var item2 = WorkOrderItem.Create(tenantA, Guid.NewGuid(), "Lavagem Completa", 100m, 45).Value!;
            var wo1 = WorkOrder.Create(tenantA, customerA.Id, vehicleA.Id, [item1]).Value!;
            var wo2 = WorkOrder.Create(tenantA, customerA.Id, vehicleA.Id, [item2]).Value!;
            await yardDbA.WorkOrders.AddRangeAsync(wo1, wo2);
            await yardDbA.SaveChangesAsync();
        }

        // 4. Seed WhatsApp Connection + Quota
        await using (var waDbA = new WhatsAppDbContext(fixture.CreateWhatsAppOptions(), accessorA))
        {
            var connA = WhatsAppConnection.Create(tenantA, $"sess-{tenantA:N}", "qr-data").Value!;
            connA.MarkConnected();
            var quotaA = TenantWhatsAppQuota.CreateDefault(tenantA, maxPerMinute: 20, maxPerDay: 500).Value!;
            quotaA.RecordSend();
            quotaA.RecordSend();

            await waDbA.WhatsAppConnections.AddAsync(connA);
            await waDbA.TenantWhatsAppQuotas.AddAsync(quotaA);
            await waDbA.SaveChangesAsync();
        }

        // Verify all 4 lookups with no tenant context (Platform realm) and AsNoTracking
        var platformAccessor = new CurrentTenantAccessor();

        await using (var tenantsRead = new TenantsDbContext(fixture.CreateTenantsOptions(), platformAccessor))
        {
            var tenantsLookup = new PlatformTenantHealthTenantsLookup(tenantsRead);
            var snapshots = await tenantsLookup.ListTenantSnapshotsAsync();

            Assert.Contains(snapshots, s => s.TenantId == tenantA && s.TenantStatus == TenantStatus.Active.ToString());
            Assert.Contains(snapshots, s => s.TenantId == tenantB && s.TenantStatus == TenantStatus.Trial.ToString());
            Assert.Empty(tenantsRead.ChangeTracker.Entries());
        }

        await using (var billingRead = new BillingDbContext(fixture.CreateBillingOptions(), platformAccessor))
        {
            var billingLookup = new PlatformTenantHealthBillingLookup(billingRead);
            var snapshots = await billingLookup.GetTenantBillingSnapshotsAsync();

            Assert.True(snapshots.TryGetValue(tenantA, out var snapA));
            Assert.Equal(TenantSubscriptionStatus.Active.ToString(), snapA!.SubscriptionStatus);
            Assert.Equal(199.90m, snapA.MonthlyPrice);
            Assert.Null(snapA.TrialEndsAtUtc);

            Assert.True(snapshots.TryGetValue(tenantB, out var snapB));
            Assert.Equal(TenantSubscriptionStatus.Trial.ToString(), snapB!.SubscriptionStatus);
            Assert.NotNull(snapB.TrialEndsAtUtc);
            Assert.Empty(billingRead.ChangeTracker.Entries());
        }

        await using (var yardRead = new YardOperationsDbContext(fixture.CreateYardOperationsOptions(), platformAccessor))
        {
            var yardLookup = new PlatformTenantHealthYardLookup(yardRead);
            var currentStart = todayBrazil.StartOfDayUtc();
            var currentEnd = todayBrazil.EndOfDayUtc();
            var prevStart = todayBrazil.AddDays(-1).StartOfDayUtc();
            var prevEnd = todayBrazil.AddDays(-1).EndOfDayUtc();

            var snapshots = await yardLookup.GetTenantYardSnapshotsAsync(currentStart, currentEnd, prevStart, prevEnd);

            Assert.True(snapshots.TryGetValue(tenantA, out var snapA));
            Assert.Equal(2, snapA!.WorkOrdersInPeriod);
            Assert.Equal(0, snapA.PreviousPeriodWorkOrders);
            Assert.NotNull(snapA.LastWorkOrderAtUtc);
            Assert.False(snapshots.ContainsKey(tenantB));
            Assert.Empty(yardRead.ChangeTracker.Entries());
        }

        await using (var waRead = new WhatsAppDbContext(fixture.CreateWhatsAppOptions(), platformAccessor))
        {
            var waLookup = new PlatformTenantHealthWhatsAppLookup(waRead);
            var snapshots = await waLookup.GetTenantWhatsAppSnapshotsAsync(todayBrazil);

            Assert.True(snapshots.TryGetValue(tenantA, out var snapA));
            Assert.True(snapA!.IsConfigured);
            Assert.Equal(WhatsAppConnectionStatus.Connected.ToString(), snapA.ConnectionStatus);
            Assert.Equal(2, snapA.QuotaUsed);
            Assert.Equal(500, snapA.QuotaLimit);

            // Stale reference day must report 0 QuotaUsed
            var staleSnapshots = await waLookup.GetTenantWhatsAppSnapshotsAsync(todayBrazil.AddDays(1));
            Assert.Equal(0, staleSnapshots[tenantA].QuotaUsed);
            Assert.Empty(waRead.ChangeTracker.Entries());
        }
    }
}
