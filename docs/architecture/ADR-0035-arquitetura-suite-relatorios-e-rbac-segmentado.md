# ADR-0035: Arquitetura da Suíte de Relatórios, Contratos Cross-Module e RBAC Segmentado

## Status
Aceito (Fundação R1.2 Implementada)

## Contexto
O **Lava Aê (Lavaway SaaS)** precisa oferecer inteligência gerencial para dois públicos distintos sem comprometer o encapsulamento do Monolito Modular, o isolamento multi-tenant (`TenantId`) nem a performance do banco SQL Server compartilhado:

1. **Suíte do Lojista (`/reports`):** visão Financeira & Fluxo de Caixa, fechamentos diários com divergências, extrato detalhado e produção/comissões por colaborador, com visibilidade estritamente segmentada por perfil (`Administrator`, `Receptionist`, `Operator` e perfis personalizados `CustomRole`).
2. **Suíte da Plataforma (`/platform/reports`):** visão executiva de Saúde, Engajamento e Risco de Churn por Tenant, complementando o painel de observabilidade (`ADR-0022`) para operadores de backoffice com permissão `PlatformPermission.ViewSystemMetrics`.

Era necessário estabelecer uma fundação arquitetural única que discipline:
- Como os módulos trocam dados analíticos sem acoplar `DbContext`s;
- Como o RBAC impede escalação de privilégio entre perfis da loja e entre os realms *Tenant* e *Platform*;
- Como janelas temporais respeitam o fuso oficial do negócio (`BrazilTime`, `ADR-0032`) com proteção contra consultas excessivas.

---

## Decisões Arquiteturais

### 1. Isolamento Modular e Contratos de Leitura Cross-Module
* Nenhum módulo pode consultar diretamente tabelas ou `DbContext`s de outro módulo (regra garantida em CI via `NetArchTest` em `ModuleBoundaryTests`).
* Cruzamentos analíticos entre módulos ocorrem exclusivamente por **Portas de Leitura (Lookup Interfaces)** enxutas declaradas em `CarWashSaaS.Shared.Contracts`:
  * **Lojista:** o módulo `Billing` (`FinancialReportApplicationService`) consulta `CashTransaction` e `DailyCashClosing` no próprio `BillingDbContext` e obtém totais de comissões de `YardOperations` via porta dedicada (`ICommissionSummaryLookup`).
  * **Plataforma:** o host `CarWashSaaS.Api` (`PlatformTenantHealthReportService`) consolida sinais de saúde e risco de churn agregados por `TenantId` por meio das portas `IGlobalTenantLookup`, `IPlatformBillingMetricsLookup`, `IPlatformYardMetricsLookup` e `IPlatformWhatsAppObservabilityLookup` em consultas em lote (sem N+1), sempre utilizando `.AsNoTracking()` e projeções SQL.
* Todas as operações de aplicação retornam `Result<T>` (sem uso de exceções para controle de fluxo).

### 2. Isolamento Multi-Tenant (`TenantId`)
* Todos os relatórios do Lojista dependem obrigatoriamente de `ICurrentTenantAccessor.TenantId` resolvido pelo pipeline JWT (`tenant_id`) e protegido por Global Query Filters (`IMustHaveTenant`, `ADR-0001`).
* Relatórios da Plataforma operam exclusivamente no realm `Platform` (`user_realm = Platform`), nunca reutilizam políticas de loja e registram exportações sensíveis na trilha `AdministrativeAuditEvent` (`ADR-0018`).

### 3. RBAC Segmentado por Perfil (`ShopRole`, `CustomRole` e `PlatformRole`)
As políticas de autorização foram centralizadas em `AuthorizationPolicyConfiguration` (`CarWashSaaS.Api.Authentication`), registradas no `Program.cs` e referenciadas por constantes de domínio em `AuthorizationPolicyNames` (`ShopRole.cs`) e `PlatformAuthorizationPolicyNames` (`PlatformRole.cs`):

| Política | Público | Quem tem acesso | Escopo de Dados |
| :--- | :--- | :--- | :--- |
| `ViewReportsPolicy` | Lojista | `Administrator`, `Receptionist`, `Operator`, ou `CustomRole` com `ViewReports`/`ConfigureStore` | Acesso base ao hub `/reports`; `Operator` visualiza apenas própria produção/comissão |
| `ViewOperationalReportsPolicy` | Lojista | `Administrator`, `Receptionist`, ou `CustomRole` com `ConfigureStore` ou (`ViewReports` + `ManageCashier`) | Visão operacional limitada: movimentações e fechamentos recentes (sem comparativos gerenciais ou resultado líquido) |
| `ViewFinancialReportsPolicy` | Lojista | `Administrator` ou `CustomRole` com `ConfigureStore` | Visão gerencial completa: KPIs consolidados, comparativos de período, comissões, divergências e resultado líquido |
| `ExportReportsPolicy` | Lojista | `Administrator` ou `CustomRole` com `ConfigureStore` | Exportação síncrona CSV e PDF dos relatórios do estabelecimento |
| `PlatformReportsPolicy` | Plataforma | `SuperAdmin`, `PlatformSupport`, `PlatformBillingAdmin`, `PlatformAuditor` (perfis com `PlatformPermission.ViewSystemMetrics`) ou claim `platform_permission = ViewSystemMetrics` | Relatório de Saúde, Engajamento & Risco de Churn e exportações da plataforma |

**Invariantes de Segurança (Defense-in-Depth):**
* Todas as políticas de relatório do Lojista rejeitam explicitamente tokens do realm `Platform` (`!IsPlatformRealm`), prevenindo vazamento de contexto entre realms.
* Tokens do Lojista não carregam roles de plataforma nem `platform_permission`, sendo bloqueados (`403 Forbidden`) na `PlatformReportsPolicy`.
* No domínio puro (`CarWashSaaS.Identity.Domain`), `ShopRolePermissions.GetReportAccessLevel(ShopRole)` e `ShopRolePermissions.CanExportReports(ShopRole)` expressam o contrato de visibilidade (`FullManagerial`, `OperationalLimited`, `OwnProductionOnly`, `None`), enquanto `PlatformRolePermissions.CanViewPlatformReports(PlatformRole)` valida `PlatformPermission.ViewSystemMetrics`.

### 4. Padronização Temporal (`BrazilTime`) e Limite de 365 Dias
* Toda persistência permanece em UTC (`DateTimeOffset.UtcNow`), conforme `ADR-0032`.
* A resolução de datas comerciais ("Hoje", "Mês atual", "Mês anterior") e o recorte diário de caixa/comissões utilizam exclusivamente `BrazilTime` (`UTC-03:00`), convertendo início/fim do intervalo para UTC antes da consulta no SQL Server.
* **Período padrão:** primeiro dia do mês atual até `BrazilTime.Today`.
* **Validação obrigatória na entrada:**
  * `startDate > endDate` retorna erro de validação (`400 BadRequest`).
  * Intervalos superiores a **365 dias** são rejeitados com mensagem clara, protegendo consultas síncronas e exportações CSV/PDF contra degradação de memória e latência.
* **Comparativo de período anterior equivalente:** calculado deterministicamente deslocando exatamente a mesma quantidade de dias imediatamente antes de `startDate`.

---

## Diagrama Arquitetural (Mermaid)

```mermaid
flowchart TD
    subgraph Clients["Clientes Blazor WASM"]
        ShopUI["Suíte do Lojista (/reports)"]
        PlatUI["Suíte da Plataforma (/platform/reports)"]
    end

    subgraph AuthZ["Camada de Autorização (AuthorizationPolicyConfiguration)"]
        PShopBase["ViewReportsPolicy\n(Admin / Recep / Oper / ViewReports)"]
        PShopOp["ViewOperationalReportsPolicy\n(Admin / Recep / ViewReports+ManageCashier)"]
        PShopFin["ViewFinancialReportsPolicy & ExportReportsPolicy\n(Admin / ConfigureStore)"]
        PPlat["PlatformReportsPolicy\n(PlatformPermission.ViewSystemMetrics)"]
    end

    subgraph Contracts["CarWashSaaS.Shared.Contracts (Ports + DateRange ≤ 365d + BrazilTime)"]
        CComm["ICommissionSummaryLookup"]
        CPlat["IPlatformBillingMetricsLookup\nIPlatformYardMetricsLookup\nIPlatformWhatsAppObservabilityLookup\nIGlobalTenantLookup"]
    end

    subgraph Modules["Módulos Isolados (DbContext Próprio + AsNoTracking)"]
        Billing["Billing\n(CashTransaction, DailyCashClosing,\nTenantSaasSubscription)"]
        Yard["YardOperations\n(WorkOrder, CommissionRule)"]
        Tenants["Tenants\n(Tenant, StoreProfile)"]
        WhatsApp["WhatsApp\n(WhatsAppConnection, Quota)"]
    end

    ShopUI --> PShopBase & PShopOp & PShopFin
    PlatUI --> PPlat

    PShopBase & PShopOp & PShopFin --> Billing
    Billing --> CComm -.-> Yard
    PPlat --> CPlat
    CPlat -.-> Tenants & Billing & Yard & WhatsApp
```

---

## Consequências

### Positivas
* **Segurança verificável:** a extração de `AuthorizationPolicyConfiguration` permite testar a matriz completa de políticas reais do ASP.NET Core diretamente em testes automatizados (`ReportsAuthorizationPolicyTests`), além dos testes de domínio (`ShopRolePermissionsTests` e `PlatformRolePermissionsTests`).
* **Evolução modular sem retrabalho:** novas fases do Roadmap (R2, R3, R4 e R5 com `SaasFeature.AdvancedReports`) reutilizam diretamente as mesmas políticas, contratos de período e padrões de lookup.
* **Isolamento garantido:** proteção explícita contra acesso cross-tenant e cross-realm, preservando as regras do `NetArchTest`.

### Mitigações
* **Consultas analíticas em períodos longos (até 365 dias):** mitigadas com `.AsNoTracking()`, projeções agregadas em SQL e índices compostos por `(TenantId, OccurredAtUtc)`, `(TenantId, ClosingDate)` e `(TenantId, CreatedAtUtc)` previstos na Fase R4.3.
* **Perfis customizados (`CustomRole`):** mantêm compatibilidade retroativa com as 13 permissões existentes em `ShopPermission`, evitando migrações destrutivas no schema `identity`.
