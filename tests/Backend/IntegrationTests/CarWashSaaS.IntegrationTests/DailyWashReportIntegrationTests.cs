using System.Text;
using CarWashSaaS.Api.Services.Reports;
using CarWashSaaS.Shared.Configuration;
using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.YardOperations.Application;
using CarWashSaaS.YardOperations.Domain;
using CarWashSaaS.YardOperations.Infrastructure;

namespace CarWashSaaS.IntegrationTests;

public sealed class DailyWashReportExportTests
{
    [Fact]
    public void DailyWashReportCsvGenerator_Should_Emit_Utf8_Bom_PtBr_And_Descending_Daily_Rows()
    {
        var report = BuildSampleReport(daysCount: 3);
        var store = new StoreProfileDto(
            Id: Guid.NewGuid(),
            TenantId: Guid.NewGuid(),
            LegalName: "Lava Jato Central Ltda",
            TradeName: "Lava Jato Central",
            Cnpj: "12345678000190",
            Phone: "(11) 99999-0000",
            Street: "Av. Paulista, 100",
            City: "São Paulo",
            State: "SP",
            PostalCode: "01310-100",
            LogoUrl: null,
            BrandPrimaryColor: null,
            BrandSecondaryColor: null,
            InspectionPhotoRetentionDays: 90);

        var bytes = DailyWashReportCsvGenerator.Generate(
            report,
            store,
            generatedAtUtc: new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero));

        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("Lava Jato Central", text);
        Assert.Contains("Total de Lavagens;15;10;50,00%", text);
        Assert.Contains("Data;Dia da Semana;Total;Concluídas;Retiradas;Em Andamento", text);

        // Mais recente primeiro (12/12 antes de 10/12)
        var idx12 = text.IndexOf("12/12/2026;", StringComparison.Ordinal);
        var idx10 = text.IndexOf("10/12/2026;", StringComparison.Ordinal);
        Assert.True(idx12 > 0 && idx10 > idx12);
    }

    [Fact]
    public void DailyWashReportPdfGenerator_Should_Generate_Valid_MultiPage_Pdf()
    {
        var report = BuildSampleReport(daysCount: 65);
        var bytes = DailyWashReportPdfGenerator.Generate(
            report,
            generatedAtUtc: new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero));

        Assert.NotEmpty(bytes);
        var ascii = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-1.4", ascii);
        Assert.Contains("%%EOF", ascii);
        Assert.Contains("RELATORIO QUANTITATIVO DE LAVAGENS POR DIA", ascii);
        Assert.Contains("Pagina 2 de", ascii);
    }

    private static DailyWashReportDto BuildSampleReport(int daysCount)
    {
        var startDate = new DateOnly(2026, 12, 10);
        var endDate = startDate.AddDays(daysCount - 1);
        var series = Enumerable.Range(0, daysCount)
            .Select(offset =>
            {
                var date = startDate.AddDays(offset);
                var total = offset % 3 == 1 ? 0 : 5;
                var completed = total > 0 ? 4 : 0;
                var pickedUp = total > 0 ? 3 : 0;
                var inProgress = total - completed;
                return new DailyWashRowDto(date, total, completed, pickedUp, inProgress);
            })
            .ToList();

        return new DailyWashReportDto(
            StartDate: startDate,
            EndDate: endDate,
            PreviousPeriodStartDate: startDate.AddDays(-daysCount),
            PreviousPeriodEndDate: startDate.AddDays(-1),
            TotalDays: daysCount,
            Preset: ReportPeriodPreset.Custom,
            StatusFilter: DailyWashStatusFilter.All,
            TotalWashes: MetricComparisonDto.Create(15, 10),
            ActiveDaysCount: series.Count(r => r.TotalCount > 0),
            AverageWashesPerActiveDay: 5.0m,
            CompletedCount: series.Sum(r => r.CompletedCount),
            PickedUpCount: series.Sum(r => r.PickedUpCount),
            InProgressCount: series.Sum(r => r.InProgressCount),
            DailySeries: series);
    }
}

[Collection(SqlServerFixture.CollectionName)]
public sealed class DailyWashReportTenantIntegrationTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task DailyWashReport_Should_Isolate_Tenants_And_Return_Day_Orders_DrillDown()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        var accessorA = new CurrentTenantAccessor();
        accessorA.SetTenant(tenantA);

        DateOnly targetDateBrt;

        await using (var dbA = new YardOperationsDbContext(fixture.CreateYardOperationsOptions(), accessorA))
        {
            var customerA = Customer.Create(tenantA, "Carlos Cliente", "11999990001").Value!;
            var vehicleA = Vehicle.Create(tenantA, customerA.Id, "ABC1D23", VehicleSize.HatchSedan).Value!;
            var itemA = WorkOrderItem.Create(tenantA, Guid.NewGuid(), "Lavagem Completa", 80m, 45, 1, "Lavagem").Value!;
            var orderA = WorkOrder.Create(tenantA, customerA.Id, vehicleA.Id, [itemA]).Value!;
            orderA.AssignOperator(Guid.NewGuid(), "Operador João");
            targetDateBrt = DateOnly.FromDateTime(orderA.CreatedAtUtc.ToBrazilTime().DateTime);

            await dbA.Customers.AddAsync(customerA);
            await dbA.Vehicles.AddAsync(vehicleA);
            await dbA.WorkOrders.AddAsync(orderA);
            await dbA.SaveChangesAsync();
        }

        var accessorB = new CurrentTenantAccessor();
        accessorB.SetTenant(tenantB);

        await using (var dbB = new YardOperationsDbContext(fixture.CreateYardOperationsOptions(), accessorB))
        {
            var customerB = Customer.Create(tenantB, "Outro Tenant", "11999990002").Value!;
            var vehicleB = Vehicle.Create(tenantB, customerB.Id, "ZZZ9Z99", VehicleSize.Suv).Value!;
            var itemB = WorkOrderItem.Create(tenantB, Guid.NewGuid(), "Polimento", 150m, 90, 1, "Estética").Value!;
            var orderB = WorkOrder.Create(tenantB, customerB.Id, vehicleB.Id, [itemB]).Value!;

            await dbB.Customers.AddAsync(customerB);
            await dbB.Vehicles.AddAsync(vehicleB);
            await dbB.WorkOrders.AddAsync(orderB);
            await dbB.SaveChangesAsync();
        }

        await using (var dbReadA = new YardOperationsDbContext(fixture.CreateYardOperationsOptions(), accessorA))
        {
            var service = new DailyWashReportApplicationService(new DailyWashReportRepository(dbReadA));

            var reportResult = await service.GetDailyReportAsync(
                tenantA,
                new DateRangeQuery(targetDateBrt, targetDateBrt, ReportPeriodPreset.Custom));

            Assert.True(reportResult.IsSuccess);
            Assert.Equal(1m, reportResult.Value!.TotalWashes.CurrentValue);
            Assert.Equal(1, reportResult.Value!.ActiveDaysCount);

            var dayOrdersResult = await service.GetDayOrdersAsync(tenantA, targetDateBrt);
            Assert.True(dayOrdersResult.IsSuccess);
            var orderDto = Assert.Single(dayOrdersResult.Value!.Orders);
            Assert.Equal("ABC1D23", orderDto.LicensePlate);
            Assert.Equal("Carlos Cliente", orderDto.CustomerName);
            Assert.Equal("Lavagem Completa", orderDto.ServicesSummary);
            Assert.Equal("Operador João", orderDto.OperatorName);
        }
    }
}
