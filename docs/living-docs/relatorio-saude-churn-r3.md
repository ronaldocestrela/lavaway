# Relatório de Saúde, Engajamento & Risco de Churn da Plataforma — Fase R3

Este documento viva descreve a arquitetura cross-module, o motor transparente de classificação de risco (`TenantHealthRiskClassifier`), o serviço de agregação (`PlatformTenantHealthReportService`), o endpoint REST `/platform/reports/tenant-health` e as especificações executáveis da suíte da Plataforma.

Referência arquitetural: [ADR-0035](../architecture/ADR-0035-arquitetura-suite-relatorios-e-rbac-segmentado.md).

---

## 1. Arquitetura Cross-Module (Agregação em Lote sem N+1)

```mermaid
flowchart TD
    subgraph UI["Frontend Blazor WASM (/platform/reports)"]
        Page["PlatformReportsPage.razor"]
        Client["PlatformReportsApiClient"]
        Page --> Client
    end

    subgraph API["CarWashSaaS.Api"]
        Endpoint["GET /platform/reports/tenant-health\n(Policy: PlatformReportsPolicy)"]
        Service["PlatformTenantHealthReportService"]
        Classifier["TenantHealthRiskClassifier\n(Regras Transparentes R3.1)"]
        Endpoint --> Service --> Classifier
    end

    subgraph Contracts["CarWashSaaS.Shared.Contracts (Ports em Lote)"]
        PTenants["IPlatformTenantHealthTenantsLookup"]
        PBilling["IPlatformTenantHealthBillingLookup"]
        PYard["IPlatformTenantHealthYardLookup"]
        PWhats["IPlatformTenantHealthWhatsAppLookup"]
    end

    subgraph Modules["Módulos Isolados (AsNoTracking + GroupBy por TenantId)"]
        Tenants["Tenants"]
        Billing["Billing"]
        Yard["YardOperations"]
        WhatsApp["WhatsApp"]
    end

    Client -->|JWT Bearer Platform| Endpoint
    Service -->|Task.WhenAll| PTenants & PBilling & PYard & PWhats
    PTenants -.-> Tenants
    PBilling -.-> Billing
    PYard -.-> Yard
    PWhats -.-> WhatsApp
```

---

## 2. Árvore de Decisão do Motor de Risco (`TenantHealthRiskClassifier`)

```mermaid
flowchart TD
    Start["Tenant Snapshot + Billing + Yard + WhatsApp"] --> Canceled{"SubscriptionStatus\n== Canceled?"}
    Canceled -->|Sim| OutCanceled["Filtrado por padrão\n(incluído apenas se Status=Canceled\nou IncludeCanceled=true)"]
    Canceled -->|Não| HR1{"Delinquent ou\nGracePeriod?"}

    HR1 -->|Sim| HighRisk["HighRisk\n(Inadimplente / Carência)"]
    HR1 -->|Não| HR2{"Active/Trial,\nConta >= 48h e\n>= 7 dias sem OS?"}
    HR2 -->|Sim| HighRisk2["HighRisk\n(X dias sem OS)"]
    HR2 -->|Não| WCheck{"Atende regra de Atenção?\n• Queda > 40% nas OS (base >= 5)\n• Trial expira em <= 3 dias\n• WhatsApp configurado e Offline"}

    WCheck -->|Sim| Warning["Warning\n(Lista explícita de RiskReasons)"]
    WCheck -->|Não| Healthy["Healthy\n(Sem alertas disparados)"]
```

---

## 3. Regras de KPI e Ordenação

- **`MrrAtRisk`:** soma do `MonthlyPrice` de todos os tenants no recorte classificados como `HighRisk` ou `Warning`.
- **`ActiveTenantsRatePercentage`:** percentual de tenants no recorte com `WorkOrdersInPeriod > 0`.
- **Recorte Temporal (`BrazilTime`):** validado por `ReportDateRangeValidator` (padrão mês atual, máximo 365 dias) com cálculo determinístico do período anterior equivalente.
- **Ordenação padrão:** `RiskLevel` decrescente (`HighRisk` → `Warning` → `Healthy`), desempate por `MonthlyPrice` desc, `DaysSinceLastActivity` desc e `TenantName` asc. Suporta `sortBy` em `risk`, `mrr`, `inactivity`, `delta` e `name`.

---

## 4. Especificações Executáveis (Testes Automatizados)

- **`PlatformTenantHealthReportServiceTests`** (`tests/Backend/IntegrationTests/CarWashSaaS.IntegrationTests/PlatformTenantHealthReportServiceTests.cs`):
  - Valida `Delinquent` e `GracePeriod` -> `HighRisk`.
  - Valida `>= 7 dias` sem OS após `48h` de criação -> `HighRisk`; conta com `< 48h` -> `Healthy`.
  - Valida queda `> 40%` com base anterior `>= 5 OS` -> `Warning`; base `< 5 OS` -> `Healthy`.
  - Valida `Trial` expirando em `<= 3 dias` -> `Warning`.
  - Valida WhatsApp configurado e `Offline` -> `Warning`.
  - Valida exclusão padrão de `Canceled` (e inclusão explícita via `Status=Canceled`), filtros (`PlanTier`, `Status`, `RiskLevel`, `Search`), ordenação (`risk`, `mrr`, `inactivity`, `delta`, `name`), cálculo de `MrrAtRisk` e `ActiveTenantsRatePercentage`, e rejeição de intervalos `> 365 dias`.
- **`ModuleBoundaryTests`** (`tests/Backend/ArchitectureTests/CarWashSaaS.ArchitectureTests/ModuleBoundaryTests.cs`):
  - Garante isolamento modular e conformidade hexagonal.
