# Relatório Financeiro & Fluxo de Caixa do Lojista — Fase R2

Este documento viva descreve a arquitetura cross-module do MVP de **Relatório Financeiro & Fluxo de Caixa** (`/reports`), detalhando a integração desacoplada entre `Billing` e `YardOperations` via `ICommissionSummaryLookup`, as regras de isolamento multi-tenant (`TenantId`), o recorte temporal em `BrazilTime` e a segmentação por perfil (`Administrator`, `Receptionist`, `Operator`).

Referência arquitetural: [ADR-0035](../architecture/ADR-0035-arquitetura-suite-relatorios-e-rbac-segmentado.md).

---

## 1. Arquitetura Cross-Module (Monolito Modular + Hexagonal)

```mermaid
flowchart TD
    subgraph UI["Frontend Blazor WASM (/reports)"]
        Page["ReportsPage.razor"]
        Client["ReportsApiClient"]
        Page --> Client
    end

    subgraph API["CarWashSaaS.Api"]
        Endpoints["ReportsEndpoints\nGET /reports/financial/summary\nGET /reports/financial/closings\nGET /reports/financial/transactions"]
        AuthZ["AuthorizationPolicyConfiguration\n(ViewFinancialReportsPolicy /\nViewOperationalReportsPolicy /\nViewReportsPolicy)"]
        Endpoints --> AuthZ
    end

    subgraph Billing["Módulo Billing"]
        FinSvc["FinancialReportApplicationService"]
        CashRepo["ICashTransactionRepository &\nIDailyCashClosingRepository"]
        BillingDb[("BillingDbContext\n(schema: billing)")]
        FinSvc --> CashRepo --> BillingDb
    end

    subgraph Contracts["CarWashSaaS.Shared.Contracts (Porta Pública)"]
        DateVal["ReportDateRangeValidator\n(BrazilTime, ≤ 365 dias)"]
        CommPort["ICommissionSummaryLookup\nGetPeriodSummaryAsync(tenantId, startDate, endDate)"]
    end

    subgraph Yard["Módulo YardOperations"]
        CommSvc["CommissionSummaryLookupService"]
        Calc["CommissionCalculator (Domínio Puro)"]
        YardRepos["IWorkOrderRepository (.AsNoTracking)\nITeamMemberRepository (.AsNoTracking)\nICommissionRuleRepository (.AsNoTracking)"]
        YardDb[("YardOperationsDbContext\n(schema: yard)")]
        CommSvc --> Calc
        CommSvc --> YardRepos --> YardDb
    end

    Client -->|JWT Bearer + TenantId| Endpoints
    Endpoints --> FinSvc
    FinSvc --> DateVal
    FinSvc --> CommPort
    CommPort -.->|Implementa| CommSvc
```

---

## 2. Fluxo de Cálculo Cross-Module (Sequência)

```mermaid
sequenceDiagram
    autonumber
    actor Admin as Lojista (Administrator)
    participant API as GET /reports/financial/summary
    participant Billing as FinancialReportApplicationService
    participant Validator as ReportDateRangeValidator (BrazilTime)
    participant Port as ICommissionSummaryLookup
    participant Yard as CommissionSummaryLookupService
    participant Calc as CommissionCalculator

    Admin->>API: Requisita resumo financeiro (startDate, endDate, preset)
    API->>Billing: GetSummaryAsync(tenantId, query, isManagerialView)
    Billing->>Validator: ValidateAndResolve(query)
    alt Intervalo inválido ou > 365 dias
        Validator-->>Billing: Result.Failure(ErrorType.Validation)
        Billing-->>API: 400 Bad Request
    else Intervalo válido (StartUtc..EndUtc em BrazilTime)
        Validator-->>Billing: ResolvedDateRange + GetPreviousPeriod()
        Billing->>Billing: Agrega CashTransactions & DailyCashClosings (TenantId, AsNoTracking)
        opt Visão Gerencial (Administrator)
            Billing->>Port: GetPeriodSummaryAsync(tenantId, currentStart, currentEnd)
            Port->>Yard: Consulta WorkOrders + TeamMembers + CommissionRules (TenantId, AsNoTracking)
            Yard->>Calc: CalculateItemCommission (operador principal + secundário)
            Yard-->>Port: Result<CommissionPeriodSummaryDto>
            Billing->>Port: GetPeriodSummaryAsync(tenantId, prevStart, prevEnd)
            Port-->>Billing: Result<CommissionPeriodSummaryDto> (período anterior)
            Billing->>Billing: Calcula NetOperationalResult = TotalIncome - TotalBleeds - TotalCommissions
        end
        Billing-->>API: Result<FinancialReportSummaryDto>
        API-->>Admin: 200 OK
    end
```

---

## 3. Regras de Negócio & Isolamento (`ICommissionSummaryLookup`)

1. **Disponibilidade em Todos os Planos (MVP):**
   - `CommissionSummaryLookupService` não aplica bloqueio por `SaasFeature.Commissions`, garantindo que o relatório financeiro do MVP funcione em qualquer plano (retornando `TotalCommission = 0` quando o estabelecimento não possuir regras de comissão configuradas).
2. **Atribuição Dupla de Operadores (`ADR-0031`):**
   - Considera tanto `AssignedOperatorId` quanto `AssignedSecondaryOperatorId` em cada `WorkOrder`, reaproveitando integralmente o motor puro `CommissionCalculator.CalculateItemCommission`.
3. **Recorte Temporal Oficial (`BrazilTime`):**
   - As datas `DateOnly` são convertidas via `StartOfDayUtc()` e `EndOfDayUtc()` (`UTC-03:00`), respeitando a regra de `PaidAtUtc ?? CreatedAtUtc` e o limite máximo de 365 dias (`ReportDateRangeValidator.MaxRangeDays`).
4. **Isolamento Multi-Tenant & Performance:**
   - Todas as consultas filtram explicitamente por `TenantId` além do Global Query Filter do `YardOperationsDbContext`, utilizam `.AsNoTracking()` e eliminam consultas N+1 a clientes e veículos.
5. **Registro de DI Modular:**
   - Exposto via `YardOperationsServiceCollectionExtensions.AddYardOperationsCommissionSummaryLookup()` em `CarWashSaaS.YardOperations.Infrastructure`.

---

## 4. Especificações Executáveis (Testes Automatizados)

- **Testes Unitários (`CommissionSummaryLookupServiceTests`):**
  - `tests/Backend/UnitTests/CarWashSaaS.UnitTests/YardOperations/CommissionSummaryLookupServiceTests.cs` — valida `tenantId` vazio, `endDate < startDate`, limite > 365 dias, soma de operadores principal + secundário, fronteira de meia-noite em `BrazilTime` (`23:30 BRT` vs `00:15 BRT`), isolamento Tenant A vs Tenant B e retorno zerado sem regras/OS.
- **Testes de Integração & DI (`CommissionSummaryLookupIntegrationTests` & `YardOperationsCommissionDiTests`):**
  - `tests/Backend/IntegrationTests/CarWashSaaS.IntegrationTests/CommissionSummaryLookupIntegrationTests.cs` — valida registro de DI, cálculo real em SQL Server, `ChangeTracker` vazio (`.AsNoTracking()`) e isolamento multi-tenant entre Tenant A e Tenant B.
- **Testes de Arquitetura (`ModuleBoundaryTests`):**
  - Garante que `YardOperations.Application` não referencia `Infrastructure` nem outros módulos, comunicando-se exclusivamente via `CarWashSaaS.Shared.Contracts`.
