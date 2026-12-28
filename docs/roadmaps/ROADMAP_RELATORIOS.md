# Roadmap de Relatórios & Inteligência Gerencial — Lava Aê (Lavaway SaaS)

Este roadmap organiza o planejamento técnico e de produto da suíte de relatórios do **Lava Aê**, cobrindo tanto a operação dos estabelecimentos (**Lojista / Tenant**) quanto a gestão executiva da operação SaaS (**Plataforma / SuperAdmin**).

O plano começa por um **MVP enxuto de alto impacto** (1 relatório essencial por público, liberado em todos os planos com tela interativa e exportação CSV/PDF) e estabelece a fundação modular para a expansão futura do hub de relatórios.

---

## 1. Princípios e Decisões Arquiteturais

1. **Dois públicos, duas suítes complementares:**
   - **Lojista (Tenant):** Hub dedicado em `/reports`, aproveitando a permissão `ShopPermission.ViewReports` já existente em `ShopRole.cs`, mas com visibilidade segmentada por perfil.
   - **Plataforma (SuperAdmin):** Nova visão em `/platform/reports` (ou aba integrada ao menu da Plataforma), complementando o `PlatformMetricsOverviewDto` já existente em `PlatformObservabilityPage.razor` sem duplicar métricas.
2. **Disponibilidade por plano SaaS:**
   - Os relatórios do **MVP** (tela interativa + exportação **CSV** e **PDF**) ficam **liberados em todos os planos**.
   - Relatórios avançados das fases pós-MVP poderão ser acoplados ao hub e controlados via `SaasFeature` (ex.: `SaasFeature.AdvancedReports`).
3. **Padrão temporal e proteção de performance:**
   - Fuso horário oficial do negócio (`BrazilTime`), padrão inicial **Mês atual**.
   - Atalhos rápidos obrigatórios: `Hoje`, `7 dias`, `30 dias`, `Mês atual`, `Mês anterior` e `Personalizado`.
   - Limite máximo de **365 dias** por consulta e exportação síncrona.
4. **Arquitetura Modular Monolith:**
   - Cada módulo (`Billing`, `YardOperations`, `Tenants`, `WhatsApp`) mantém o encapsulamento de seu banco/entidades e expõe contratos enxutos de leitura em `CarWashSaaS.Shared.Contracts` quando houver cruzamento entre módulos (ex.: cruzar `Billing` com comissões de `YardOperations`, ou consolidar saúde de tenants na API da Plataforma).

```mermaid
flowchart TD
    subgraph Lojista["Suíte do Lojista (/reports)"]
        Admin["Administrator\n(Visão Completa + Exportação)"]
        Recep["Receptionist\n(Movimentações/Fechamentos Recentes)"]
        Oper["Operator\n(Própria Produção/Comissão)"]
        HubLoja["Hub de Relatórios do Lojista"]
        Admin --> HubLoja
        Recep --> HubLoja
        Oper --> HubLoja
    end

    subgraph Plataforma["Suíte da Plataforma (/platform/reports)"]
        Super["SuperAdmin / Support /\nBillingAdmin / Auditor"]
        HubPlat["Relatório de Saúde & Risco de Churn"]
        Super --> HubPlat
    end

    subgraph Modulos["Módulos Backend (.NET 10)"]
        Billing["Billing\n(CashTransaction, DailyCashClosing,\nTenantSaasSubscription)"]
        Yard["YardOperations\n(WorkOrder, CommissionRule,\nWorkOrderStatusHistory)"]
        Tenants["Tenants\n(Tenant, StoreProfile)"]
        WhatsApp["WhatsApp\n(WhatsAppConnection,\nTenantWhatsAppQuota)"]
    end

    HubLoja --> Billing
    HubLoja --> Yard
    HubPlat --> Tenants
    HubPlat --> Billing
    HubPlat --> Yard
    HubPlat --> WhatsApp
```

---

## 2. Visão Geral das Fases

```mermaid
flowchart LR
    R1["Fase R1:\nFundação, RBAC &\nComponentes de UI"] --> R2["Fase R2 (MVP):\nLojista — Financeiro &\nFluxo de Caixa"]
    R2 --> R3["Fase R3 (MVP):\nPlataforma — Saúde &\nRisco de Churn"]
    R3 --> R4["Fase R4 (MVP):\nExportação CSV/PDF,\nÍndices & Testes"]
    R4 --> R5["Fase R5 (Pós-MVP):\nCatálogo Avançado &\nGating por SaasFeature"]
```

---

## Fase R1: Fundação, Permissões & Componentes Reutilizáveis

**Objetivo:** Preparar a infraestrutura compartilhada de contratos, controle de acesso segmentado, validação de períodos e blocos visuais no Blazor para sustentar tanto o MVP quanto os relatórios futuros sem retrabalho.

### R1.1 Contratos de Período e Validação Compartilhada
- [ ] Criar em `CarWashSaaS.Shared.Contracts` um conjunto de contratos base para relatórios (`ReportPeriodPreset`, `DateRangeQuery`, `MetricComparisonDto` com valor atual, valor anterior e variação percentual).
- [ ] Implementar validador central de intervalo de datas:
  - Padrão quando omitido: primeiro dia do mês atual até hoje (`BrazilTime.Today`).
  - Rejeitar `startDate > endDate` com `400 BadRequest`.
  - Rejeitar intervalos superiores a **365 dias** com mensagem clara ao usuário.
- [ ] Criar helper de cálculo do **período anterior equivalente** (mesma quantidade de dias imediatamente anterior ao `startDate`) para comparativos percentuais consistentes.

### R1.2 Segmentação de Acesso por Perfil (`ShopRole` & `PlatformRole`)
- [ ] Revisar as políticas em `CarWashSaaS.Identity.Domain/ShopRole.cs` e `Program.cs` para garantir visibilidade segmentada nos endpoints de relatórios do lojista:
  - **`Administrator`** (ou perfis customizados com permissão financeira/relatórios): acesso total ao relatório Financeiro & Fluxo de Caixa (KPIs consolidados, comparativos, comissões, divergências, extrato e exportações).
  - **`Receptionist`**: acesso limitado à visão operacional de movimentações e fechamentos recentes (sem consolidado mensal/anual nem comparativos gerenciais ou resultado líquido).
  - **`Operator`**: acesso restrito à própria produção/comissão (redirecionado ou filtrado automaticamente pelo próprio `TeamMemberId` / usuário autenticado).
- [ ] Garantir acesso ao relatório da Plataforma para perfis com `PlatformPermission.ViewSystemMetrics` (`SuperAdmin`, `PlatformSupport`, `PlatformBillingAdmin`, `PlatformAuditor`).

### R1.3 Biblioteca de Componentes de Relatórios (Blazor WASM)
- [ ] Criar componentes reutilizáveis em `CarWashSaaS.Client.Components/Reports/`:
  - `ReportPeriodFilter.razor`: barra de atalhos (`Hoje`, `7d`, `30d`, `Mês atual`, `Mês anterior`, `Personalizado`) + validação visual do limite de 365 dias.
  - `ReportKpiCard.razor`: card de indicador com valor formatado (`pt-BR`), variação percentual vs período anterior (badge verde/vermelho/neutro) e tooltip explicativo.
  - `ReportExportMenu.razor`: botões de exportação **CSV** e **PDF** com estado de loading e download via blob JS interop.
  - Componentes leves de gráficos responsivos em SVG/CSS (ex.: barras/linha para evolução diária e barras horizontais/rosca para mix de meios de pagamento), mantendo o bundle Blazor WASM enxuto.
- [ ] Adicionar entradas de navegação em `NavMenu.razor`:
  - Menu do Lojista: **Relatórios** (`/reports`), visível conforme perfil.
  - Menu da Plataforma: **Saúde & Churn** (ou **Relatórios**) em `/platform/reports`.

---

## Fase R2 (MVP Lojista): Financeiro & Fluxo de Caixa por Período

**Objetivo:** Dar ao dono do lava-rápido visão consolidada e acionável do dinheiro que entra, sai e sobra no período, cruzando o caixa operacional com as comissões da equipe e destacando divergências de fechamento.

### R2.1 Contratos e Cruzamento entre Módulos
- [ ] Criar contratos em `CarWashSaaS.Shared.Contracts/FinancialReportContracts.cs`:
  - `FinancialReportSummaryDto`:
    - **Bloco Fluxo de Caixa:** `TotalIncome`, `AverageTicket`, `IncomeTransactionsCount`, `TotalSupplies`, `TotalBleeds`, `NetCashFlow` (`Income + Supplies - Bleeds`), cada um com comparativo do período anterior (`PreviousValue`, `DeltaPercentage`).
    - **Bloco Gerencial (separado do fluxo de caixa):** `TotalCommissions`, `NetOperationalResult` (`TotalIncome - TotalBleeds - TotalCommissions`), com aviso claro de que comissões refletem a regra vigente do período.
    - **Séries para Gráficos:** `DailySeries` (`Date`, `Income`, `Bleeds`, `Supplies`, `NetFlow`) e `PaymentMethodBreakdown` (`PaymentMethod`, `Amount`, `Count`, `SharePercentage`).
    - **Resumo de Fechamentos:** `ClosedDaysCount`, `DaysWithDivergenceCount`, `TotalDivergenceAmount`.
  - `FinancialClosingRowDto`: data, status (`Closed`/`Reopened`), responsável, total entradas, esperado em gaveta, contado em gaveta, `CashDifference`, observações.
  - `FinancialTransactionRowDto`: data/hora (`BrazilTime`), tipo (`Income`/`Supply`/`Bleed`), forma de pagamento, valor, descrição, referência de OS (`WorkOrderId`), operador responsável.
- [ ] Expor uma interface leve em `CarWashSaaS.Shared.Contracts` (ex.: `ICommissionSummaryLookup`) implementada por `YardOperations` para que o serviço financeiro em `Billing` obtenha o total de comissões do período sem acoplamento direto de banco.

### R2.2 Serviço de Aplicação e Endpoints REST
- [ ] Implementar `FinancialReportApplicationService` em `CarWashSaaS.Billing.Application`:
  - Consultar `CashTransaction` e `DailyCashClosing` filtrados por `TenantId` e intervalo em UTC convertido a partir de `BrazilTime`.
  - Calcular período anterior equivalente para os KPIs.
  - Aplicar regra de visibilidade por perfil (quando `Receptionist`, omitir totais consolidados gerenciais/comparativos e restringir janela operacional).
- [ ] Mapear endpoints em `src/Backend/CarWashSaaS.Api/Endpoints/ReportsEndpoints.cs` (ou extensão de `CashierEndpoints.cs`):
  - `GET /reports/financial/summary?startDate=&endDate=`
  - `GET /reports/financial/closings?startDate=&endDate=&onlyDivergent=`
  - `GET /reports/financial/transactions?startDate=&endDate=&type=&paymentMethod=&search=&page=&pageSize=`

### R2.3 Interface Blazor (`ReportsPage.razor`)
- [ ] Criar `src/Frontend/CarWashSaaS.Client.Core/ReportsApiClient.cs` para consumir os novos endpoints.
- [ ] Criar `src/Frontend/CarWashSaaS.Client.Web/Pages/ReportsPage.razor` estruturada como **Hub de Relatórios** (com abas/seletor de relatório preparado para crescer).
- [ ] Implementar a visualização **Financeiro & Fluxo de Caixa**:
  - Barra de filtros com `ReportPeriodFilter` e `ReportExportMenu`.
  - Linha 1 (Fluxo de Caixa): Cards de Receita Bruta, Ticket Médio, Suprimentos, Sangrias e Saldo de Caixa (todos com variação %).
  - Linha 2 (Resultado Gerencial — somente `Administrator`): Cards de Comissões do Período e Resultado Líquido (`Receita − Sangrias − Comissões`).
  - Área de Gráficos: Evolução diária (Entradas vs Sangrias/Saldo) + Distribuição por forma de pagamento (`Pix`, `Dinheiro`, `Crédito`, `Débito`).
  - Aba/Seção **Fechamentos Diários**: tabela com filtro rápido "Somente com divergência" e destaque visual para `CashDifference != 0`.
  - Aba/Seção **Extrato Detalhado**: tabela paginada com filtros por tipo, forma de pagamento e busca por descrição/operador.
- [ ] Para `Operator`: exibir diretamente o bloco de **Minhas Comissões / Produção** (reaproveitando `/yard/commissions/report` filtrado para o próprio operador).

### R2.4 Relatório Quantitativo de Lavagens por Dia (Lojista)
- [x] Contratos em `CarWashSaaS.Shared.Contracts/DailyWashReportContracts.cs` (`DailyWashReportDto`, `DailyWashRowDto`, `DailyWashDayOrdersDto`, `DailyWashOrderItemDto`, `DailyWashStatusFilter`).
- [x] Serviço `DailyWashReportApplicationService` e repositório `DailyWashReportRepository` no módulo `YardOperations` (reaproveitando índice composto `WorkOrders (TenantId, CreatedAtUtc)`):
  - Contabiliza cada Ordem de Serviço (`WorkOrder`) como 1 lavagem com base em `CreatedAtUtc` em `BrazilTime`.
  - Preenche todos os dias do período (incluindo dias com `0` lavagens), calcula variação percentual vs período anterior equivalente, dias com movimento e média por dia ativo.
  - Quebra por status: **Concluídas** (`ReadyForPickup`), **Retiradas** (`PickedUpAtUtc != null`) e **Em Andamento**, com filtro opcional (`all`, `completed`, `in_progress`).
  - Drill-down sob demanda por data listando as OS do dia (horário Brasília, placa, cliente, serviços, operador e status).
- [x] Endpoints em `ReportsEndpoints.cs`:
  - `GET /reports/washes/daily?startDate=&endDate=&preset=&status=` (`Administrator` e `Receptionist`, período completo em todos os planos)
  - `GET /reports/washes/daily/{date}/orders?status=` (drill-down por data)
  - `GET /reports/washes/export?format=csv|pdf&startDate=&endDate=&preset=&status=` (somente `Administrator`, resumo + consolidado dia a dia)
- [x] Nova aba **Lavagens por Dia** em `ReportsPage.razor` com filtro de status, KPI total + variação %, gráfico de barras diário, tabela consolidada (mais recente primeiro) expansível por dia e exportação CSV/PDF.

---

## Fase R3 (MVP Plataforma SaaS): Saúde, Engajamento & Risco de Churn por Tenant

**Objetivo:** Permitir que a equipe da plataforma identifique proativamente quais lava-rápidos estão em risco de cancelar, inadimplentes ou perdendo engajamento, com regras transparentes e ação imediata.

### R3.1 Regras Transparentes de Classificação de Risco
- [ ] Definir e documentar o motor de classificação em 3 níveis com lista explícita de motivos (`Reasons: IReadOnlyList<string>`):
  - **Alto Risco (`HighRisk`)** — dispara se atender a qualquer condição:
    1. Assinatura em status `Delinquent` ou `GracePeriod`.
    2. **7 ou mais dias** sem criação de nenhuma Ordem de Serviço (`WorkOrder`) para tenants `Active` ou `Trial` (após 48h da criação da conta).
  - **Atenção (`Warning`)** — dispara se não for Alto Risco e atender a qualquer condição:
    1. Queda **> 40%** no volume de OS no período selecionado em comparação ao período anterior equivalente (quando o período anterior teve base mínima relevante, ex.: ≥ 5 OS).
    2. Tenant em `Trial` com expiração em **≤ 3 dias** (`TrialEndsAtUtc`).
    3. Instância de WhatsApp configurada porém **Offline** (`WhatsAppConnectionStatus`).
  - **Saudável (`Healthy`)**: demais tenants ativos/trial sem alertas disparados.
  - *(Tenants já `Canceled` podem ser filtrados separadamente para não poluir a fila de retenção ativa.)*

### R3.2 Contratos, Agregação Cross-Module e Endpoint
- [ ] Criar `CarWashSaaS.Shared.Contracts/PlatformTenantHealthContracts.cs`:
  - `PlatformTenantHealthReportDto`: KPIs de topo (`TotalTenants`, `HighRiskCount`, `WarningCount`, `HealthyCount`, `MrrAtRisk`, `ActiveTenantsRatePercentage`) + lista paginada/ordenada de `TenantHealthRowDto`.
  - `TenantHealthRowDto`: `TenantId`, `TenantName`, `PlanTier`, `SubscriptionStatus`, `MonthlyPrice` (MRR), `WorkOrdersInPeriod`, `PreviousPeriodWorkOrders`, `WorkOrdersDeltaPercentage`, `LastWorkOrderAtUtc`, `DaysSinceLastActivity`, `WhatsAppStatus`, `WhatsAppQuotaUsed`, `WhatsAppQuotaLimit`, `RiskLevel`, `RiskReasons`, `TrialEndsAtUtc`.
- [ ] Estender lookups leves em `Shared.Contracts` (ou adicionar métodos aos lookups já existentes `IPlatformBillingMetricsLookup`, `IPlatformYardMetricsLookup`, `IPlatformWhatsAppObservabilityLookup`) para retornar agregados agrupados por `TenantId` em consultas eficientes (sem N+1).
- [ ] Implementar `PlatformTenantHealthReportService` em `CarWashSaaS.Api/Services/` (seguindo o padrão de `PlatformObservabilityApplicationService.cs`).
- [ ] Mapear endpoint `GET /platform/reports/tenant-health?startDate=&endDate=&riskLevel=&planTier=&status=&search=&sortBy=&sortDir=` em `PlatformObservabilityEndpoints.cs` (ou novo `PlatformReportsEndpoints.cs`).

### R3.3 Interface Blazor (`PlatformReportsPage.razor`)
- [ ] Criar métodos correspondentes no cliente HTTP da plataforma em `CarWashSaaS.Client.Core`.
- [ ] Criar `src/Frontend/CarWashSaaS.Client.Web/Pages/PlatformReportsPage.razor`:
  - Barra de período (`ReportPeriodFilter`) + filtros por **Faixa de Risco**, **Plano**, **Status** e busca por nome do tenant + `ReportExportMenu`.
  - Cards de KPI: Tenants em **Alto Risco**, Tenants em **Atenção**, **Saudáveis** e **MRR em Risco (R$)**.
  - Tabela ordenável por risco, MRR, dias sem atividade ou variação de OS, exibindo badges coloridos com os **motivos explícitos** (ex.: `Inadimplente`, `11 dias sem OS`, `WhatsApp offline`, `Queda de 52% nas OS`).
  - **Ação rápida por linha:** botão/link direto para abrir o detalhe do tenant em `GlobalTenantsPage` (para suporte, verificação de faturas ou impersonação).

---

## Fase R4 (MVP): Exportação CSV & PDF, Performance e Verificação

**Objetivo:** Garantir que ambos os relatórios do MVP possam ser baixados em formatos prontos para contabilidade/diretoria, com queries rápidas e cobertura de testes automatizados.

### R4.1 Exportação CSV (Padrão Excel PT-BR)
- [ ] Criar utilitário compartilhado de geração CSV no backend:
  - Encoding **UTF-8 com BOM** (`\uFEFF`) para acentuação correta ao abrir direto no Microsoft Excel.
  - Separador `;`, números decimais e datas em `pt-BR`, e sanitização contra CSV Injection (escapar valores iniciados com `=`, `+`, `-`, `@`).
- [ ] Endpoints de exportação CSV:
  - `GET /reports/financial/export?format=csv&startDate=&endDate=...` (respeitando filtros e perfil do usuário).
  - `GET /platform/reports/tenant-health/export?format=csv&startDate=&endDate=...`

### R4.2 Exportação PDF Gerencial
- [ ] Reaproveitar o padrão nativo de geração de PDF já consolidado no repositório (`WorkOrderReceiptPdfGenerator` / `CustomerDossierPdfGenerator`) criando geradores dedicados com suporte a **múltiplas páginas e cabeçalho/rodapé repetido**:
  - `FinancialReportPdfGenerator`: cabeçalho com nome/dados da loja (`StoreProfile`), período filtrado, resumo de KPIs + comparativo, tabela por forma de pagamento, tabela de fechamentos (destacando divergências) e extrato resumido.
  - `PlatformTenantHealthPdfGenerator`: cabeçalho Lava Aê Plataforma, período, KPIs de risco e MRR em risco, e tabela dos tenants filtrados ordenados por criticidade com motivos.
- [ ] Disponibilizar os downloads nos mesmos endpoints com `format=pdf`, retornando `application/pdf` e `Content-Disposition` com nome amigável (ex.: `lavaway-financeiro-2026-12-01-a-2026-12-28.pdf`).

### R4.3 Performance, Índices & Auditoria
- [ ] Validar índices compostos no EF Core / SQL Server para consultas por período:
  - `CashTransactions (TenantId, OccurredAtUtc)`
  - `DailyCashClosings (TenantId, ClosingDate)`
  - `WorkOrders (TenantId, CreatedAtUtc)`
- [ ] Garantir uso de `.AsNoTracking()` e projeções SQL (`GroupBy` / `Select`) em todas as queries analíticas.
- [ ] Registrar evento em `AdministrativeAuditEvent` quando um usuário da plataforma exportar o relatório de saúde de tenants (governança e rastreabilidade).

### R4.4 Testes Automatizados e Validação
- [ ] **Testes Unitários:**
  - Cálculo de período anterior equivalente e rejeição de intervalos > 365 dias.
  - Cálculo de fluxo de caixa, divergências de fechamento e resultado líquido pós-comissão.
  - Regras de classificação de risco (`HighRisk`, `Warning`, `Healthy`) e geração da lista de motivos (incluindo edge cases de trial novo < 48h e queda de OS com base pequena).
  - Geração de CSV (BOM, separador `;`, escape de CSV Injection) e PDF (retorno não vazio, assinatura `%PDF-`).
- [ ] **Testes de Integração / Segurança:**
  - Isolamento multi-tenant (`TenantId`) garantindo que um lojista nunca acesse dados de outro.
  - Matriz de autorização por perfil (`Administrator` vs `Receptionist` vs `Operator`, e perfis da Plataforma).
- [ ] **Validação End-to-End (Blazor):**
  - Testar filtros, troca de atalhos de período, estados vazios (sem movimentações), download de CSV/PDF e responsividade mobile/desktop.

---

## Fase R5 (Pós-MVP): Expansão do Catálogo & Monetização via `SaasFeature`

**Objetivo:** Evoluir os hubs criados no MVP para uma plataforma completa de BI para lava-rápidos e gestão SaaS, usando os relatórios avançados como alavanca de upgrade de plano.

### R5.1 Gating de Recursos Avançados
- [ ] Adicionar `AdvancedReports` em `CarWashSaaS.Shared.Contracts/SaasFeature.cs` e mapear nos planos `SaasPlan` elegíveis (mantendo os relatórios do MVP sempre liberados em todos os planos).
- [ ] No Hub `/reports`, exibir os relatórios avançados com estado de preview/upgrade para tenants em planos iniciais.

### R5.2 Novos Relatórios — Suíte do Lojista
| Relatório | Dados Base no Sistema | Principais Métricas | Sugestão de Plano |
| :--- | :--- | :--- | :--- |
| **Mix de Serviços & Porte de Veículos** | `WorkOrderItem`, `Service`, `ServicePrice`, `VehicleSize` | Ranking de serviços por volume e receita, ticket médio por porte, receita líquida pós-comissão por serviço | Essencial / Pro |
| **Operação, Pátio & Produtividade** | `WorkOrderStatusHistory`, `YardCapacity`, `TeamMember` | Tempo médio por etapa do Kanban, gargalos, mapa de calor de horários de pico, produção por operador | `AdvancedReports` |
| **Retenção, Recorrência & Assinaturas** | `Customer`, `WorkOrder`, `CustomerSubscription`, `SubscriptionUsage`, `LoyaltyTransaction` | Clientes novos vs recorrentes, taxa de retorno, clientes inativos, MRR e taxa de uso das assinaturas, resgates de fidelidade | `AdvancedReports` |
| **Agendamentos & No-Show** | `Booking`, `BookingOrigin`, `BookingStatus` | Taxa de comparecimento vs no-show/cancelamento, conversão por origem (Chatbot WhatsApp vs balcão) | `AdvancedReports` |
| **Qualidade & Vistorias** | `VehicleInspection`, `InspectionDamage`, `PostServicePhoto`, pesquisas pós-venda | Adesão à vistoria e fotos antes/depois, avarias mais frequentes, correlação com NPS/satisfação | `AdvancedReports` |

### R5.3 Novos Relatórios — Suíte da Plataforma SaaS
| Relatório | Dados Base no Sistema | Principais Métricas |
| :--- | :--- | :--- |
| **Faturamento & Inadimplência SaaS** | `SaasInvoice`, `TenantSaasSubscription`, `SaasPlan` | Receita faturada vs recebida vs vencida, aging de inadimplência (1-15d, 16-30d, 30+d), upgrades/downgrades |
| **Funil de Aquisição, Trial & Campanhas** | `CampaignLink`, `Tenant`, `TenantSaasSubscription` | Cliques, cadastros em trial, taxa de conversão trial → pagante e tempo médio de conversão por campanha/UTM |
| **Consumo de Recursos & Custos por Tenant** | `TenantQuotaUsage`, `TenantWhatsAppQuota`, `ChatbotConversationSession`, `WhatsAppDeliveryAttempt` | Consumo de mensagens WhatsApp, sessões de Chatbot IA, volume de storage de fotos e taxa de falhas por tenant |

### R5.4 Automação Futura (Opcional)
- [ ] Envio agendado de resumo gerencial (diário/semanal) via WhatsApp ou e-mail para o `Administrator` do lava-rápido, reaproveitando os serviços de relatório construídos nas Fases R2 e R4.
