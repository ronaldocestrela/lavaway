# Fundação da Suíte de Relatórios & RBAC Segmentado — Fase R1.2

Este documento viva descreve a segmentação de acesso por perfil (`ShopRole`, `CustomRole` e `PlatformRole`), o fluxo de autorização das suítes de relatórios do **Lojista** (`/reports`) e da **Plataforma** (`/platform/reports`) e as especificações executáveis que validam a matriz de segurança.

Referência arquitetural: [ADR-0035](../architecture/ADR-0035-arquitetura-suite-relatorios-e-rbac-segmentado.md).

---

## 1. Fluxo de Segmentação de Acesso (RBAC)

```mermaid
flowchart LR
    Req["Requisição Autenticada\n(JWT Bearer)"] --> Realm{"user_realm == Platform?"}

    Realm -->|Sim| PlatCheck{"Possui PlatformRole com\nViewSystemMetrics ou\nclaim platform_permission?"}
    PlatCheck -->|Sim| PlatOk["200 OK — PlatformReportsPolicy\n(Saúde & Risco de Churn)"]
    PlatCheck -->|Não| DenyPlat["403 Forbidden"]

    Realm -->|Não - Tenant| ShopTier{"Nível de Permissão\nna Loja"}
    ShopTier -->|"Administrator ou\nConfigureStore"| TierFull["FullManagerial\nViewFinancialReportsPolicy\nExportReportsPolicy\n(KPIs, Comissões, CSV/PDF)"]
    ShopTier -->|"Receptionist ou\n(ViewReports + ManageCashier)"| TierOp["OperationalLimited\nViewOperationalReportsPolicy\n(Movimentações e Fechamentos Recentes)"]
    ShopTier -->|"Operator ou\napenas ViewReports"| TierOwn["OwnProductionOnly\nViewReportsPolicy\n(Própria Produção e Comissões)"]
    ShopTier -->|"Sem ViewReports\ne sem ConfigureStore"| DenyShop["403 Forbidden"]
```

---

## 2. Sequência de Validação em Endpoints de Relatórios

```mermaid
sequenceDiagram
    autonumber
    actor User as Usuário (Lojista ou Plataforma)
    participant API as CarWashSaaS.Api
    participant AuthZ as IAuthorizationService (AuthorizationPolicyConfiguration)
    participant TenantMW as TenantResolverMiddleware
    participant Svc as Report Application Service

    User->>API: GET /reports/... ou /platform/reports/... (Bearer JWT)
    API->>TenantMW: Extrai tenant_id (se realm Tenant)
    API->>AuthZ: Avalia política nomeada (ex.: ViewFinancialReportsPolicy / PlatformReportsPolicy)
    alt Política negada (perfil insuficiente ou cross-realm)
        AuthZ-->>API: AuthorizationResult.Failed()
        API-->>User: 403 Forbidden
    else Política satisfeita
        AuthZ-->>API: AuthorizationResult.Success()
        API->>Svc: Executa consulta com DateRange (BrazilTime, <= 365 dias)
        Svc-->>API: Result<T>.Success(dto)
        API-->>User: 200 OK (payload segmentado ao perfil)
    end
```

---

## 3. Matriz de Autorização Executável

| Perfil / Cenário | `ViewReportsPolicy` | `ViewOperationalReportsPolicy` | `ViewFinancialReportsPolicy` | `ExportReportsPolicy` | `PlatformReportsPolicy` |
| :--- | :---: | :---: | :---: | :---: | :---: |
| `ShopRole.Administrator` | ✅ | ✅ | ✅ | ✅ | ❌ |
| `ShopRole.Receptionist` | ✅ | ✅ | ❌ | ❌ | ❌ |
| `ShopRole.Operator` | ✅ | ❌ | ❌ | ❌ | ❌ |
| `CustomRole` (`ConfigureStore` + `ViewReports`) | ✅ | ✅ | ✅ | ✅ | ❌ |
| `CustomRole` (`ViewReports` + `ManageCashier`) | ✅ | ✅ | ❌ | ❌ | ❌ |
| `CustomRole` (somente `ViewReports`) | ✅ | ❌ | ❌ | ❌ | ❌ |
| `CustomRole` (somente `ManageCashier` + `ViewCustomers`) | ❌ | ❌ | ❌ | ❌ | ❌ |
| `PlatformRole.SuperAdmin` | ❌ | ❌ | ❌ | ❌ | ✅ |
| `PlatformRole.PlatformSupport` | ❌ | ❌ | ❌ | ❌ | ✅ |
| `PlatformRole.PlatformBillingAdmin` | ❌ | ❌ | ❌ | ❌ | ✅ |
| `PlatformRole.PlatformAuditor` | ❌ | ❌ | ❌ | ❌ | ✅ |
| Usuário de Plataforma sem `ViewSystemMetrics` | ❌ | ❌ | ❌ | ❌ | ❌ |
| Usuário não autenticado | ❌ | ❌ | ❌ | ❌ | ❌ |

---

## 4. Especificações Executáveis (Testes Automatizados)

- **Domínio (`ShopRole` & `PlatformRole`):**
  - `ShopRolePermissionsTests` (`tests/Backend/UnitTests/CarWashSaaS.UnitTests/Identity/ShopRolePermissionsTests.cs`) — valida `ShopReportAccessLevel`, `CanExportReports` e constantes em `AuthorizationPolicyNames`.
  - `PlatformRolePermissionsTests` (`tests/Backend/UnitTests/CarWashSaaS.UnitTests/Identity/PlatformRolePermissionsTests.cs`) — valida `CanViewPlatformReports` e `PlatformAuthorizationPolicyNames.PlatformReports`.
- **Políticas ASP.NET Core (`IAuthorizationService`):**
  - `ReportsAuthorizationPolicyTests` (`tests/Backend/IntegrationTests/CarWashSaaS.IntegrationTests/ReportsAuthorizationPolicyTests.cs`) — executa a matriz completa de 30+ cenários cobrindo perfis nativos, perfis customizados, bloqueio cross-realm e usuários anônimos contra `AuthorizationPolicyConfiguration.ConfigurePolicies`.
- **Fronteiras Arquiteturais:**
  - `ModuleBoundaryTests` (`tests/Backend/ArchitectureTests/CarWashSaaS.ArchitectureTests/ModuleBoundaryTests.cs`) — garante que o domínio `Identity.Domain` mantém zero dependências externas e respeita a Arquitetura Hexagonal.
