# Exportação CSV/PDF, Performance & Auditoria dos Relatórios — Fase R4

Este documento viva detalha a arquitetura de exportação síncrona (**CSV PT-BR** e **PDF Gerencial Multipágina**) das suítes de relatórios do **Lojista** (`/reports/financial/export`) e da **Plataforma** (`/platform/reports/tenant-health/export`), a proteção contra CSV Injection, a trilha de auditoria administrativa e as otimizações de banco de dados.

Referência arquitetural: [ADR-0035](../architecture/ADR-0035-arquitetura-suite-relatorios-e-rbac-segmentado.md).

---

## 1. Fluxo de Exportação & Governança (Mermaid)

```mermaid
sequenceDiagram
    autonumber
    actor User as Usuário (Administrator ou Plataforma)
    participant UI as ReportExportMenu.razor (Blazor WASM)
    participant API as ReportsEndpoints / PlatformReportsEndpoints
    participant AuthZ as ExportReportsPolicy / PlatformReportsPolicy
    participant Svc as ExportService + ReportService
    participant Gen as ReportCsvBuilder (UTF-8 BOM) / Native PDF 1.4
    participant Audit as IAuditTrailService (Plataforma)

    User->>UI: Clica em "Exportar CSV" ou "Exportar PDF"
    UI->>API: GET .../export?format=csv|pdf&startDate=...&endDate=...
    API->>AuthZ: Valida política RBAC (e TenantId no Lojista)
    AuthZ-->>API: Autorizado
    API->>Svc: Executa consulta (BrazilTime, <= 365 dias, AsNoTracking)
    Svc->>Gen: Gera arquivo (CSV UTF-8 BOM ';' ou PDF multipágina)
    opt Exportação da Plataforma
        Svc->>Audit: RecordEventAsync("PlatformReports.TenantHealthExported")
    end
    Svc-->>API: Result<ExportFile>
    API-->>UI: 200 OK (Content-Disposition: lavaway-...-YYYY-MM-DD-a-YYYY-MM-DD.{csv|pdf})
    UI->>User: Download via window.downloadFileFromBase64
```

---

## 2. Padrões de Exportação

### 2.1 CSV (Padrão Microsoft Excel PT-BR)
- Implementado pelo utilitário compartilhado `ReportCsvBuilder` (`src/Backend/CarWashSaaS.Api/Services/Reports/ReportCsvBuilder.cs`).
- **Encoding:** UTF-8 com BOM (`\uFEFF` / `0xEF 0xBB 0xBF`) para acentuação nativa ao abrir direto no Excel.
- **Separador:** `;` (ponto e vírgula) com decimais e datas em `pt-BR` (`BrazilTime`, `UTC-03:00`).
- **Segurança contra CSV Injection:** valores iniciados por `=`, `+`, `-`, `@`, `\t` ou `\r` (exceto números negativos puros em `pt-BR`) recebem prefixo `'` (apóstrofo) antes da serialização.

### 2.2 PDF Gerencial Multipágina
- Reaproveita o padrão nativo zero-dependências de geração PDF 1.4 do repositório (`WorkOrderReceiptPdfGenerator` / `CustomerDossierPdfGenerator`), evoluído para suporte a **múltiplas páginas** (`/Pages /Kids [...] /Count N`) com **cabeçalho e rodapé repetidos** (`Pagina X de Y` + timestamp em `BrazilTime`).
- **Lojista (`FinancialReportPdfGenerator`):** cabeçalho da loja (`StoreProfile`), período, KPIs + comparativo, formas de pagamento, fechamentos com destaque de divergências e extrato resumido.
- **Plataforma (`PlatformTenantHealthPdfGenerator`):** cabeçalho Lava Aê Plataforma, período, KPIs de risco + MRR em risco, tabela de tenants ordenados por criticidade com motivos explícitos.

### 2.3 Auditoria & Performance
- **Auditoria da Plataforma (`AdministrativeAuditEvent`):** toda exportação CSV ou PDF de saúde de tenants dispara `PlatformReports.TenantHealthExported` via `IAuditTrailService`, registrando ator (`ActorId`, `ActorEmail`, `ActorRole`, `ActorRealm = "Platform"`), filtros aplicados, período, `TotalTenants`, `HighRiskCount` e `MrrAtRisk`.
- **Wiring Modular DI (`Program.cs`):** conectados os 4 lookups em lote de R3.2b (`AddTenantsPlatformHealthLookup`, `AddBillingPlatformHealthLookup`, `AddYardOperationsPlatformHealthLookup`, `AddWhatsAppPlatformHealthLookup`).
- **Índices Compostos EF Core:** validados/criados índices compostos para `(TenantId, OccurredAtUtc)` em `CashTransactions`, `(TenantId, ClosingDate)` em `DailyCashClosings` e `(TenantId, CreatedAtUtc)` em `WorkOrders`.

---

## 3. Especificações Executáveis (Testes Automatizados)

- **`PlatformTenantHealthExportTests`** (`tests/Backend/IntegrationTests/CarWashSaaS.IntegrationTests/PlatformTenantHealthExportTests.cs`):
  - Valida BOM UTF-8 (`0xEF 0xBB 0xBF`), separador `;`, formatação `pt-BR` e neutralização de CSV Injection (`=HYPERLINK(...)`).
  - Valida PDF multipágina (`%PDF-1.4`, `%%EOF`, `/Count 2`, `Pagina 1 de 2`, `Pagina 2 de 2`).
  - Valida `PlatformTenantHealthExportService` para `csv` e `pdf`, nome amigável `lavaway-saude-tenants-{start}-a-{end}.{csv|pdf}`, rejeição de formato inválido e emissão obrigatória de `AdministrativeAuditEvent`.
- **`ModuleBoundaryTests`** (`tests/Backend/ArchitectureTests/CarWashSaaS.ArchitectureTests/ModuleBoundaryTests.cs`):
  - Valida fronteiras hexagonais e isolamento modular.
