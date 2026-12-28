using System.Text;
using CarWashSaaS.Api.Services;
using CarWashSaaS.Api.Services.Reports;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.IntegrationTests;

public sealed class PlatformTenantHealthExportTests
{
    private static readonly DateTimeOffset FixedNowUtc = new(2026, 12, 28, 15, 0, 0, TimeSpan.Zero);

    private sealed class FakeAuditTrailService : IAuditTrailService
    {
        public List<RecordAuditEventRequest> RecordedEvents { get; } = [];

        public Task<Result<Guid>> RecordEventAsync(RecordAuditEventRequest request, CancellationToken ct = default)
        {
            RecordedEvents.Add(request);
            return Task.FromResult(Result<Guid>.Success(Guid.NewGuid()));
        }
    }

    private sealed class FakeTenantsLookup(IReadOnlyList<TenantHealthBasicSnapshotDto> items) : IPlatformTenantHealthTenantsLookup
    {
        public Task<IReadOnlyList<TenantHealthBasicSnapshotDto>> ListTenantSnapshotsAsync(CancellationToken ct = default) =>
            Task.FromResult(items);
    }

    private sealed class FakeBillingLookup(IReadOnlyDictionary<Guid, TenantHealthBillingSnapshotDto> map) : IPlatformTenantHealthBillingLookup
    {
        public Task<IReadOnlyDictionary<Guid, TenantHealthBillingSnapshotDto>> GetTenantBillingSnapshotsAsync(CancellationToken ct = default) =>
            Task.FromResult(map);
    }

    private sealed class FakeYardLookup(IReadOnlyDictionary<Guid, TenantHealthYardSnapshotDto> map) : IPlatformTenantHealthYardLookup
    {
        public Task<IReadOnlyDictionary<Guid, TenantHealthYardSnapshotDto>> GetTenantYardSnapshotsAsync(
            DateTimeOffset currentStartUtc,
            DateTimeOffset currentEndUtc,
            DateTimeOffset previousStartUtc,
            DateTimeOffset previousEndUtc,
            CancellationToken ct = default) =>
            Task.FromResult(map);
    }

    private sealed class FakeWhatsAppLookup(IReadOnlyDictionary<Guid, TenantHealthWhatsAppSnapshotDto> map) : IPlatformTenantHealthWhatsAppLookup
    {
        public Task<IReadOnlyDictionary<Guid, TenantHealthWhatsAppSnapshotDto>> GetTenantWhatsAppSnapshotsAsync(
            DateOnly referenceDateBrazil,
            CancellationToken ct = default) =>
            Task.FromResult(map);
    }

    private static PlatformTenantHealthReportDto CreateSampleReport(int tenantCount = 2)
    {
        var rows = new List<TenantHealthRowDto>();
        for (var i = 1; i <= tenantCount; i++)
        {
            var isFirst = i == 1;
            rows.Add(new TenantHealthRowDto(
                TenantId: Guid.NewGuid(),
                TenantName: isFirst ? "=HYPERLINK(\"http://evil\") Lava" : $"Estética Auto {i:D2}",
                PlanTier: i % 2 == 0 ? "Enterprise" : "Pro",
                SubscriptionStatus: i % 3 == 0 ? "Delinquent" : "Active",
                MonthlyPrice: 199.90m,
                WorkOrdersInPeriod: i * 3,
                PreviousPeriodWorkOrders: i * 4,
                WorkOrdersDeltaPercentage: -25m,
                LastWorkOrderAtUtc: FixedNowUtc.AddHours(-i),
                DaysSinceLastActivity: i % 10,
                WhatsAppStatus: i % 2 == 0 ? "Connected" : "Offline",
                WhatsAppQuotaUsed: 40,
                WhatsAppQuotaLimit: 500,
                RiskLevel: i % 3 == 0 ? TenantHealthRiskLevel.HighRisk : i % 2 == 0 ? TenantHealthRiskLevel.Healthy : TenantHealthRiskLevel.Warning,
                RiskReasons: i % 3 == 0 ? ["Inadimplente", "10 dias sem OS"] : i % 2 == 0 ? [] : ["WhatsApp offline"],
                TrialEndsAtUtc: null,
                TenantCreatedAtUtc: FixedNowUtc.AddDays(-60)));
        }

        return new PlatformTenantHealthReportDto(
            StartDate: new DateOnly(2026, 12, 1),
            EndDate: new DateOnly(2026, 12, 28),
            PreviousPeriodStartDate: new DateOnly(2026, 11, 3),
            PreviousPeriodEndDate: new DateOnly(2026, 11, 30),
            TotalTenants: rows.Count,
            HighRiskCount: rows.Count(r => r.RiskLevel == TenantHealthRiskLevel.HighRisk),
            WarningCount: rows.Count(r => r.RiskLevel == TenantHealthRiskLevel.Warning),
            HealthyCount: rows.Count(r => r.RiskLevel == TenantHealthRiskLevel.Healthy),
            MrrAtRisk: rows.Where(r => r.RiskLevel is TenantHealthRiskLevel.HighRisk or TenantHealthRiskLevel.Warning).Sum(r => r.MonthlyPrice),
            ActiveTenantsRatePercentage: 100m,
            Tenants: rows);
    }

    [Fact]
    public void CsvGenerator_ShouldEmitUtf8Bom_SemicolonSeparator_PtBrNumbers_AndSanitizeCsvInjection()
    {
        var generator = new PlatformTenantHealthCsvGenerator();
        var report = CreateSampleReport(2);

        var result = generator.GenerateCsv(report);

        Assert.True(result.IsSuccess);
        var bytes = result.Value!;
        Assert.True(bytes.Length > 3);
        // UTF-8 BOM: EF BB BF
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains(";", text);
        Assert.Contains("01/12/2026 a 28/12/2026", text);
        Assert.Contains("199,90", text);
        // CSV injection neutralized with leading apostrophe
        Assert.Contains("'=HYPERLINK(", text);
    }

    [Fact]
    public void PdfGenerator_ShouldEmitValidMultiPagePdf_WithRepeatedHeaderAndFooter()
    {
        var generator = new PlatformTenantHealthPdfGenerator();
        var report = CreateSampleReport(60); // 60 rows forces multiple A4 pages

        var result = generator.GeneratePdf(report, FixedNowUtc);

        Assert.True(result.IsSuccess);
        var bytes = result.Value!;
        Assert.NotEmpty(bytes);

        var pdfAscii = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-1.4", pdfAscii);
        Assert.Contains("%%EOF", pdfAscii);
        Assert.Contains("/Count 2", pdfAscii);
        Assert.Contains("Pagina 1 de 2", pdfAscii);
        Assert.Contains("Pagina 2 de 2", pdfAscii);
        Assert.Contains("LAVA AE PLATAFORMA - SAUDE & RISCO DE CHURN", pdfAscii);
    }

    [Theory]
    [InlineData("csv", "text/csv; charset=utf-8", "lavaway-saude-tenants-2026-12-01-a-2026-12-28.csv")]
    [InlineData("pdf", "application/pdf", "lavaway-saude-tenants-2026-12-01-a-2026-12-28.pdf")]
    public async Task ExportService_ShouldReturnFileAndRecordAdministrativeAuditEvent(
        string format,
        string expectedContentType,
        string expectedFileName)
    {
        var tenantId = Guid.NewGuid();
        var reportService = new PlatformTenantHealthReportService(
            new FakeTenantsLookup([new(tenantId, "Lava Rápido Alpha", "Active", FixedNowUtc.AddDays(-30))]),
            new FakeBillingLookup(new Dictionary<Guid, TenantHealthBillingSnapshotDto>
            {
                [tenantId] = new(tenantId, "Pro", "Delinquent", 199m, null)
            }),
            new FakeYardLookup(new Dictionary<Guid, TenantHealthYardSnapshotDto>()),
            new FakeWhatsAppLookup(new Dictionary<Guid, TenantHealthWhatsAppSnapshotDto>()),
            () => FixedNowUtc);

        var auditTrail = new FakeAuditTrailService();
        var exportService = new PlatformTenantHealthExportService(
            reportService,
            new PlatformTenantHealthCsvGenerator(),
            new PlatformTenantHealthPdfGenerator(),
            auditTrail);

        var actor = new PlatformExportActorContext(
            ActorId: Guid.NewGuid(),
            ActorEmail: "auditor@lavaway.com",
            ActorRole: "PlatformAuditor",
            IpAddress: "127.0.0.1",
            UserAgent: "xUnit-Test");

        var result = await exportService.ExportAsync(
            format,
            new PlatformTenantHealthQuery(StartDate: new DateOnly(2026, 12, 1), EndDate: new DateOnly(2026, 12, 28)),
            actor);

        Assert.True(result.IsSuccess);
        Assert.Equal(expectedContentType, result.Value!.ContentType);
        Assert.Equal(expectedFileName, result.Value.FileName);
        Assert.NotEmpty(result.Value.Bytes);

        var audit = Assert.Single(auditTrail.RecordedEvents);
        Assert.Equal(PlatformTenantHealthExportService.AuditActionName, audit.Action);
        Assert.Equal("Platform", audit.ActorRealm);
        Assert.Equal(actor.ActorEmail, audit.ActorEmail);
        Assert.Equal(expectedFileName, audit.TargetId);
        Assert.Contains(format, audit.DetailsJson ?? string.Empty);
    }

    [Fact]
    public async Task ExportService_ShouldRejectUnsupportedFormat_WithoutRecordingAuditEvent()
    {
        var reportService = new PlatformTenantHealthReportService(
            new FakeTenantsLookup([]),
            new FakeBillingLookup(new Dictionary<Guid, TenantHealthBillingSnapshotDto>()),
            new FakeYardLookup(new Dictionary<Guid, TenantHealthYardSnapshotDto>()),
            new FakeWhatsAppLookup(new Dictionary<Guid, TenantHealthWhatsAppSnapshotDto>()),
            () => FixedNowUtc);

        var auditTrail = new FakeAuditTrailService();
        var exportService = new PlatformTenantHealthExportService(
            reportService,
            new PlatformTenantHealthCsvGenerator(),
            new PlatformTenantHealthPdfGenerator(),
            auditTrail);

        var actor = new PlatformExportActorContext(Guid.NewGuid(), "admin@lavaway.com", "SuperAdmin", null, null);
        var result = await exportService.ExportAsync("xlsx", new PlatformTenantHealthQuery(), actor);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Empty(auditTrail.RecordedEvents);
    }
}
