using System.Text;
using CarWashSaaS.Api.Services.Reports;
using CarWashSaaS.Billing.Application;
using CarWashSaaS.Billing.Domain;
using CarWashSaaS.Billing.Infrastructure;
using CarWashSaaS.Shared.Configuration;
using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.YardOperations.Domain;
using CarWashSaaS.YardOperations.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CarWashSaaS.IntegrationTests;

public sealed class FinancialReportExportTests
{
    [Fact]
    public void ReportCsvBuilder_Should_Emit_Utf8_Bom_Semicolon_PtBr_And_Sanitize_Csv_Injection()
    {
        var csv = new ReportCsvBuilder();
        csv.AddHeader("Campo", "Valor", "Observação");
        csv.AddRow("FormulaIgual", "=SUM(A1:A5)", "ok");
        csv.AddRow("FormulaMais", "+1+1", "ok");
        csv.AddRow("FormulaMenos", "-CMD|' /C calc'!A0", "ok");
        csv.AddRow("FormulaArroba", "@SUM(1,2)", "ok");
        csv.AddRow("FormulaTab", "\t=1+1", "ok");
        csv.AddRow("NumeroNegativo", ReportCsvBuilder.FormatDecimal(-15.50m), "Com;ponto-e-virgula");
        csv.AddRow("DataBrt", ReportCsvBuilder.FormatDateTimeBrazil(new DateTimeOffset(2026, 12, 11, 1, 30, 0, TimeSpan.Zero)), "ok");

        var bytes = csv.ToUtf8BytesWithBom();

        // Verifica UTF-8 BOM (EF BB BF)
        Assert.True(bytes.Length > 3);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var content = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("Campo;Valor;Observação\r\n", content);
        Assert.Contains("FormulaIgual;'=SUM(A1:A5);ok\r\n", content);
        Assert.Contains("FormulaMais;'+1+1;ok\r\n", content);
        Assert.Contains("FormulaMenos;'-CMD|' /C calc'!A0;ok\r\n", content);
        Assert.Contains("FormulaArroba;'@SUM(1,2);ok\r\n", content);
        Assert.Contains("FormulaTab;'\t=1+1;ok\r\n", content);
        Assert.Contains("NumeroNegativo;-15,50;\"Com;ponto-e-virgula\"\r\n", content);
        Assert.Contains("DataBrt;10/12/2026 22:30;ok\r\n", content);
    }

    [Fact]
    public void FinancialReportCsvGenerator_Should_Generate_Complete_Excel_PtBr_Csv_With_Sanitization()
    {
        var (summary, closings, transactions, store) = BuildSampleReportData(transactionCount: 2);

        var bytes = FinancialReportCsvGenerator.Generate(
            summary,
            closings,
            transactions,
            store,
            generatedAtUtc: new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero));

        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("Lava Jato Estrela", text);
        Assert.Contains("01/12/2026 a 28/12/2026", text);
        Assert.Contains("Receita Bruta (R$);1500,00;1000,00;50,00%", text);
        Assert.Contains("Resultado Operacional Líquido (R$);1150,00;750,00;53,33%", text);
        Assert.Contains("Pix;1000,00;10;66,67%", text);
        Assert.Contains("\"'=HYPERLINK(\"\"http://evil\"\")\"", text);
    }

    [Fact]
    public void FinancialReportPdfGenerator_Should_Generate_Valid_MultiPage_Pdf_With_Repeated_Header_And_Footer()
    {
        var (summary, closings, transactions, store) = BuildSampleReportData(transactionCount: 85);

        var bytes = FinancialReportPdfGenerator.Generate(
            summary,
            closings,
            transactions,
            store,
            generatedAtUtc: new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero));

        Assert.NotEmpty(bytes);
        var ascii = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-1.4", ascii);
        Assert.Contains("%%EOF", ascii);

        // Deve ter múltiplas páginas (85 transações ultrapassam 1 página)
        Assert.DoesNotContain("/Count 1 ", ascii);
        Assert.Contains("Pagina 1 de ", ascii);
        Assert.Contains("Pagina 2 de ", ascii);
        Assert.Contains("LAVA JATO ESTRELA", ascii);
        Assert.Contains(@"EXTRATO DE MOVIMENTACOES \(CONTINUACAO\)", ascii);
    }

    [Fact]
    public void EfCoreModels_Should_Define_Required_Composite_Indexes_For_Reports()
    {
        var accessor = new CurrentTenantAccessor();

        var billingOptions = new DbContextOptionsBuilder<BillingDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=ModelCheckOnly;Trusted_Connection=True;")
            .Options;
        using var billingDb = new BillingDbContext(billingOptions, accessor);

        var cashTxEntity = billingDb.Model.FindEntityType(typeof(CashTransaction))!;
        Assert.Contains(cashTxEntity.GetIndexes(), idx =>
            idx.Properties.Select(p => p.Name).SequenceEqual(["TenantId", "OccurredAtUtc"]));

        var closingEntity = billingDb.Model.FindEntityType(typeof(DailyCashClosing))!;
        Assert.Contains(closingEntity.GetIndexes(), idx =>
            idx.Properties.Select(p => p.Name).SequenceEqual(["TenantId", "ClosingDate"]));

        var yardOptions = new DbContextOptionsBuilder<YardOperationsDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=ModelCheckOnly;Trusted_Connection=True;")
            .Options;
        using var yardDb = new YardOperationsDbContext(yardOptions, accessor);

        var workOrderEntity = yardDb.Model.FindEntityType(typeof(WorkOrder))!;
        Assert.Contains(workOrderEntity.GetIndexes(), idx =>
            idx.Properties.Select(p => p.Name).SequenceEqual(["TenantId", "CreatedAtUtc"]));
    }

    private static (
        FinancialReportSummaryDto Summary,
        IReadOnlyList<FinancialClosingRowDto> Closings,
        IReadOnlyList<FinancialTransactionRowDto> Transactions,
        StoreProfileDto Store) BuildSampleReportData(int transactionCount)
    {
        var summary = new FinancialReportSummaryDto(
            StartDate: new DateOnly(2026, 12, 1),
            EndDate: new DateOnly(2026, 12, 28),
            PreviousPeriodStartDate: new DateOnly(2026, 11, 3),
            PreviousPeriodEndDate: new DateOnly(2026, 11, 30),
            IsManagerialView: true,
            TotalIncome: MetricComparisonDto.Create(1500m, 1000m),
            AverageTicket: MetricComparisonDto.Create(100m, 100m),
            IncomeTransactionsCount: MetricComparisonDto.Create(15m, 10m),
            TotalSupplies: MetricComparisonDto.Create(200m, 100m),
            TotalBleeds: MetricComparisonDto.Create(150m, 100m),
            NetCashFlow: MetricComparisonDto.Create(1550m, 1000m),
            TotalCommissions: MetricComparisonDto.Create(200m, 150m),
            NetOperationalResult: MetricComparisonDto.Create(1150m, 750m),
            CommissionRuleNotice: FinancialReportApplicationService.DefaultCommissionRuleNotice,
            DailySeries: [new FinancialDailySeriesPointDto(new DateOnly(2026, 12, 10), 500m, 50m, 100m, 550m)],
            PaymentMethodBreakdown:
            [
                new PaymentMethodBreakdownDto(PaymentMethodConstants.Pix, "Pix", 1000m, 10, 66.67m),
                new PaymentMethodBreakdownDto(PaymentMethodConstants.Cash, "Dinheiro", 500m, 5, 33.33m)
            ],
            ClosedDaysCount: 2,
            DaysWithDivergenceCount: 1,
            TotalDivergenceAmount: -15m);

        var closings = new List<FinancialClosingRowDto>
        {
            new(Guid.NewGuid(), new DateOnly(2026, 12, 10), "Closed", new DateTimeOffset(2026, 12, 10, 22, 0, 0, TimeSpan.Zero), "Gestor", 500m, 200m, 185m, -15m, "Falta troco"),
            new(Guid.NewGuid(), new DateOnly(2026, 12, 11), "Closed", new DateTimeOffset(2026, 12, 11, 22, 0, 0, TimeSpan.Zero), "Gestor", 400m, 150m, 150m, 0m, null)
        };

        var transactions = new List<FinancialTransactionRowDto>(transactionCount);
        for (var i = 0; i < transactionCount; i++)
        {
            var utc = new DateTimeOffset(2026, 12, 10, 14, 0, 0, TimeSpan.Zero).AddMinutes(i * 5);
            transactions.Add(new FinancialTransactionRowDto(
                Id: Guid.NewGuid(),
                OccurredAtUtc: utc,
                OccurredAtBrazil: utc.ToBrazilTime(),
                Type: CashTransactionTypeConstants.Income,
                PaymentMethod: PaymentMethodConstants.Pix,
                Amount: 80m,
                Description: i == 0 ? "=HYPERLINK(\"http://evil\")" : $"Lavagem completa #{i + 1}",
                WorkOrderId: Guid.NewGuid(),
                RegisteredByUserName: "Atendente",
                ExternalReference: null));
        }

        var store = new StoreProfileDto(
            Id: Guid.NewGuid(),
            TenantId: Guid.NewGuid(),
            LegalName: "Lava Jato Estrela Ltda",
            TradeName: "Lava Jato Estrela",
            Cnpj: "12345678000199",
            Phone: "(11) 99999-0000",
            Street: "Av. Paulista, 1000",
            City: "Sao Paulo",
            State: "SP",
            PostalCode: "01310-100",
            LogoUrl: null,
            BrandPrimaryColor: null,
            BrandSecondaryColor: null,
            InspectionPhotoRetentionDays: 90);

        return (summary, closings, transactions, store);
    }
}
