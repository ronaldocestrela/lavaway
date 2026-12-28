namespace CarWashSaaS.Shared.Contracts;

/// <summary>
/// Classificação transparente de risco de churn/engajamento de um tenant na plataforma.
/// </summary>
public enum TenantHealthRiskLevel
{
    Healthy,
    Warning,
    HighRisk
}

/// <summary>
/// Parâmetros de filtro e ordenação do relatório de Saúde, Engajamento e Risco de Churn da Plataforma.
/// </summary>
public sealed record PlatformTenantHealthQuery(
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    ReportPeriodPreset? Preset = null,
    TenantHealthRiskLevel? RiskLevel = null,
    string? PlanTier = null,
    string? Status = null,
    string? Search = null,
    string? SortBy = null,
    string? SortDir = null,
    bool IncludeCanceled = false);

/// <summary>
/// Resposta consolidada do relatório de Saúde &amp; Risco de Churn da Plataforma.
/// </summary>
public sealed record PlatformTenantHealthReportDto(
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly PreviousPeriodStartDate,
    DateOnly PreviousPeriodEndDate,
    int TotalTenants,
    int HighRiskCount,
    int WarningCount,
    int HealthyCount,
    decimal MrrAtRisk,
    decimal ActiveTenantsRatePercentage,
    IReadOnlyList<TenantHealthRowDto> Tenants);

/// <summary>
/// Linha detalhada de saúde, engajamento e risco de churn de um tenant.
/// </summary>
public sealed record TenantHealthRowDto(
    Guid TenantId,
    string TenantName,
    string PlanTier,
    string SubscriptionStatus,
    decimal MonthlyPrice,
    int WorkOrdersInPeriod,
    int PreviousPeriodWorkOrders,
    decimal? WorkOrdersDeltaPercentage,
    DateTimeOffset? LastWorkOrderAtUtc,
    int? DaysSinceLastActivity,
    string WhatsAppStatus,
    int WhatsAppQuotaUsed,
    int WhatsAppQuotaLimit,
    TenantHealthRiskLevel RiskLevel,
    IReadOnlyList<string> RiskReasons,
    DateTimeOffset? TrialEndsAtUtc,
    DateTimeOffset TenantCreatedAtUtc);

/// <summary>
/// Snapshot cadastral básico do tenant fornecido pelo módulo Tenants.
/// </summary>
public sealed record TenantHealthBasicSnapshotDto(
    Guid TenantId,
    string TenantName,
    string TenantStatus,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Snapshot de assinatura SaaS e MRR por tenant fornecido pelo módulo Billing.
/// </summary>
public sealed record TenantHealthBillingSnapshotDto(
    Guid TenantId,
    string PlanTier,
    string SubscriptionStatus,
    decimal MonthlyPrice,
    DateTimeOffset? TrialEndsAtUtc);

/// <summary>
/// Snapshot agregado de volume de Ordens de Serviço por tenant fornecido pelo módulo YardOperations.
/// </summary>
public sealed record TenantHealthYardSnapshotDto(
    Guid TenantId,
    int WorkOrdersInPeriod,
    int PreviousPeriodWorkOrders,
    DateTimeOffset? LastWorkOrderAtUtc);

/// <summary>
/// Snapshot de conectividade e consumo de cota WhatsApp por tenant fornecido pelo módulo WhatsApp.
/// </summary>
public sealed record TenantHealthWhatsAppSnapshotDto(
    Guid TenantId,
    bool IsConfigured,
    string ConnectionStatus,
    int QuotaUsed,
    int QuotaLimit);

/// <summary>
/// Porta cross-module de leitura em lote dos tenants cadastrados (módulo Tenants).
/// </summary>
public interface IPlatformTenantHealthTenantsLookup
{
    Task<IReadOnlyList<TenantHealthBasicSnapshotDto>> ListTenantSnapshotsAsync(CancellationToken ct = default);
}

/// <summary>
/// Porta cross-module de leitura em lote das assinaturas SaaS por TenantId (módulo Billing).
/// </summary>
public interface IPlatformTenantHealthBillingLookup
{
    Task<IReadOnlyDictionary<Guid, TenantHealthBillingSnapshotDto>> GetTenantBillingSnapshotsAsync(CancellationToken ct = default);
}

/// <summary>
/// Porta cross-module de leitura em lote do volume de OS por TenantId (módulo YardOperations).
/// </summary>
public interface IPlatformTenantHealthYardLookup
{
    Task<IReadOnlyDictionary<Guid, TenantHealthYardSnapshotDto>> GetTenantYardSnapshotsAsync(
        DateTimeOffset currentStartUtc,
        DateTimeOffset currentEndUtc,
        DateTimeOffset previousStartUtc,
        DateTimeOffset previousEndUtc,
        CancellationToken ct = default);
}

/// <summary>
/// Porta cross-module de leitura em lote do status e cota WhatsApp por TenantId (módulo WhatsApp).
/// </summary>
public interface IPlatformTenantHealthWhatsAppLookup
{
    Task<IReadOnlyDictionary<Guid, TenantHealthWhatsAppSnapshotDto>> GetTenantWhatsAppSnapshotsAsync(
        DateOnly referenceDateBrazil,
        CancellationToken ct = default);
}
