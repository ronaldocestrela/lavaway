using CarWashSaaS.Billing.Application;
using CarWashSaaS.Billing.Domain;
using CarWashSaaS.Billing.Infrastructure;
using CarWashSaaS.Billing.Infrastructure.Repositories;
using CarWashSaaS.Shared.Configuration;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.IntegrationTests;

[Collection(SqlServerFixture.CollectionName)]
public sealed class FinancialReportTenantIntegrationTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task FinancialReport_Summary_Closings_And_Transactions_ShouldBeStrictlyIsolatedByTenant()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var startDate = new DateOnly(2026, 11, 10);
        var endDate = new DateOnly(2026, 11, 12);

        var accessorA = new CurrentTenantAccessor();
        accessorA.SetTenant(tenantA);

        await using (var dbA = new BillingDbContext(fixture.CreateBillingOptions(), accessorA))
        {
            var txA = CashTransaction.CreateIncome(
                tenantA,
                250m,
                PaymentMethodConstants.Pix,
                "Receita exclusiva Tenant A",
                occurredAtUtc: new DateTimeOffset(2026, 11, 11, 15, 0, 0, TimeSpan.Zero),
                registeredByUserName: "Gestor A").Value!;

            var closingA = DailyCashClosing.Close(
                tenantA,
                new DateOnly(2026, 11, 11),
                Guid.NewGuid(),
                "Gestor A",
                250m, 250m, 0m, 0m, 0m, 0m, 0m,
                actualCashInDrawer: -10m,
                notes: "Divergência Tenant A").Value!;

            await dbA.CashTransactions.AddAsync(txA);
            await dbA.DailyCashClosings.AddAsync(closingA);
            await dbA.SaveChangesAsync();
        }

        // 1. Tenant A visualiza seus próprios dados
        await using (var dbReadA = new BillingDbContext(fixture.CreateBillingOptions(), accessorA))
        {
            var serviceA = new FinancialReportApplicationService(new FinancialReportRepository(dbReadA));
            var query = new DateRangeQuery(startDate, endDate, ReportPeriodPreset.Custom);

            var summaryA = await serviceA.GetSummaryAsync(tenantA, query, isManagerialView: true);
            var closingsA = await serviceA.GetClosingsAsync(tenantA, query, onlyDivergent: true, isManagerialView: true);
            var transactionsA = await serviceA.GetTransactionsAsync(tenantA, query, isManagerialView: true);

            Assert.True(summaryA.IsSuccess);
            Assert.Equal(250m, summaryA.Value!.TotalIncome.CurrentValue);
            Assert.Equal(1, summaryA.Value.DaysWithDivergenceCount);

            Assert.True(closingsA.IsSuccess);
            Assert.Single(closingsA.Value!);

            Assert.True(transactionsA.IsSuccess);
            Assert.Equal(1, transactionsA.Value!.TotalCount);
        }

        // 2. Tenant B NÃO pode ver nenhum dado do Tenant A
        var accessorB = new CurrentTenantAccessor();
        accessorB.SetTenant(tenantB);

        await using (var dbReadB = new BillingDbContext(fixture.CreateBillingOptions(), accessorB))
        {
            var serviceB = new FinancialReportApplicationService(new FinancialReportRepository(dbReadB));
            var query = new DateRangeQuery(startDate, endDate, ReportPeriodPreset.Custom);

            var summaryB = await serviceB.GetSummaryAsync(tenantB, query, isManagerialView: true);
            var closingsB = await serviceB.GetClosingsAsync(tenantB, query, onlyDivergent: false, isManagerialView: true);
            var transactionsB = await serviceB.GetTransactionsAsync(tenantB, query, isManagerialView: true);

            Assert.True(summaryB.IsSuccess);
            Assert.Equal(0m, summaryB.Value!.TotalIncome.CurrentValue);
            Assert.Equal(0, summaryB.Value.ClosedDaysCount);
            Assert.Equal(0, summaryB.Value.DaysWithDivergenceCount);

            Assert.True(closingsB.IsSuccess);
            Assert.Empty(closingsB.Value!);

            Assert.True(transactionsB.IsSuccess);
            Assert.Equal(0, transactionsB.Value!.TotalCount);
            Assert.Empty(transactionsB.Value.Items);
        }
    }
}
