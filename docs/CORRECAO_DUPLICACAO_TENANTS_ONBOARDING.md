# Correção — Duplicação de Tenants no Cadastro de Novos Leads (Onboarding)

**Data:** 05/12/2026  
**Escopo:** Fluxo de cadastro público (`Home.razor` → `POST /auth/register-tenant` → `TenantOnboardingService`)  
**Status:** Corrigido e validado com testes automatizados

---

## 1. O Problema

### Sintoma Observado
Quando um novo lead se cadastrava pela landing page para criar sua conta e iniciar o período de teste (*trial*), o sistema gerava múltiplos registros idênticos de `Tenant` (frequentemente **5 registros** em vez de 1) na tabela `tenants.Tenants`, além de registros correspondentes em `billing.TenantSaasSubscriptions` e `billing.TenantQuotaUsages`.

### Causa Raiz
A investigação descartou multiplicação por `JOIN` na listagem global (`/platform/tenants`), retries automáticos no cliente HTTP/Nginx ou triggers no banco de dados. O defeito era causado pela combinação de **três fatores encadeados**:

1. **Persistência prematura sem transação ou rollback (`TenantOnboardingService.RegisterAsync`)**
   - O fluxo de onboarding persiste dados em três `DbContext`s distintos (`TenantsDbContext`, `BillingDbContext` e `IdentityModuleDbContext`).
   - O serviço gravava e commitava o `Tenant`, a `TenantSaasSubscription` e a `TenantQuotaUsage` no banco **antes** de chamar `userRepository.CreateUserAsync(...)`.
   - Sempre que a criação do usuário falhava, o serviço retornava `Result.Failure(...)` sem desfazer as gravações anteriores, deixando o `Tenant`, a assinatura e a cota **órfãos e definitivos** no banco.

2. **Desalinhamento da política de senha + retorno de apenas 1 erro por vez em inglês**
   - Em `Program.cs`, `AddIdentityCore<ApplicationUser>` mantinha os padrões estritos do ASP.NET Core Identity (**5 requisitos**: mínimo 6 caracteres, caractere especial, dígito, letra minúscula e letra maiúscula).
   - Entretanto, o formulário da landing page (`Home.razor`) e a validação inicial do `TenantOnboardingService` comunicavam e validavam apenas **"mínimo 6 caracteres"**.
   - Em `IdentityUserRepository.CreateUserAsync`, quando `userManager.CreateAsync` falhava, o método retornava **apenas `result.Errors.FirstOrDefault()`** (em inglês).
   - Na prática, um lead que digitava uma senha simples (ex.: `123456` ou `minhasenha`) precisava reenviar o formulário repetidamente à medida que cada regra era exibida uma por vez (1ª falha: falta símbolo → *Tenant #1 órfão*; 2ª: falta dígito → *Tenant #2 órfão*; 3ª: falta maiúscula → *Tenant #3 órfão*; 4ª: falta minúscula → *Tenant #4 órfão*; 5ª tentativa: sucesso → *Tenant #5 válido*), gerando até **5 tenants** para o mesmo cadastro.

3. **Ausência de proteção contra duplo envio concorrente (TOCTOU)**
   - Em `Home.razor`, o método `SubmitHireRequest()` não possuía guarda `if (_isSubmitting) return;` no início, permitindo disparos simultâneos em cliques rápidos antes de o Blazor re-renderizar o botão desabilitado.
   - No backend, a checagem `FindByEmailAsync` ocorria antes das gravações de `Tenant`, permitindo que requisições concorrentes com o mesmo e-mail inserissem múltiplos tenants antes de o banco barrar o segundo usuário por e-mail duplicado.

### Fluxo Antes vs. Depois

```mermaid
sequenceDiagram
    participant U as Lead (Home.razor)
    participant API as TenantOnboardingService
    participant TDB as TenantsDb / BillingDb
    participant IDB as IdentityDb (AspNetUsers)

    Note over U,IDB: ANTES (até 5 tenants órfãos por lead)
    U->>API: POST /auth/register-tenant (senha simples)
    API->>TDB: INSERT Tenant + Subscription + Quota (COMMIT)
    API->>IDB: CreateUserAsync (FALHA: regra de senha do Identity)
    API-->>U: 400 Bad Request (1 erro em inglês)
    Note right of TDB: Registros órfãos permanecem no banco a cada tentativa

    Note over U,IDB: DEPOIS (exatamente 1 tenant por lead)
    U->>API: POST /auth/register-tenant (guarda _isSubmitting)
    API->>IDB: CreateUserAsync PRIMEIRO (índice único de e-mail)
    alt Falha de validação ou e-mail duplicado
        API-->>U: 400/409 (erros traduzidos em PT-BR) — 0 writes em Tenants/Billing
    else Usuário criado com sucesso
        API->>TDB: INSERT Tenant + Subscription + Quota
        alt Exceção inesperada no banco
            API->>IDB: Rollback compensatório (DeleteUserAsync)
        end
        API-->>U: 201 Created (1 único Tenant + Usuário)
    end
```

---

## 2. O Que Foi Feito

### Backend — Onboarding e Identidade
- **`src/Backend/CarWashSaaS.Api/Services/TenantOnboardingService.cs`**
  - Reordenado o fluxo de `RegisterAsync` para instanciar o `Tenant` em memória (obtendo `tenant.Id`) e executar `userRepository.CreateUserAsync(...)` **antes** de qualquer gravação em `TenantsDbContext` ou `BillingDbContext`.
  - Unificado o `SaveChangesAsync` de `TenantSaasSubscription` e `TenantQuotaUsage` no mesmo commit do `BillingDbContext`.
  - Adicionado bloco `try/catch` com **rollback compensatório** (`userRepository.DeleteUserAsync(adminUser.Id)`), garantindo que uma exceção inesperada ao persistir `Tenant` ou `Billing` não deixe usuário órfão bloqueando novas tentativas do lead.
- **`src/Backend/Modules/Identity/CarWashSaaS.Identity.Application/IIdentityUserRepository.cs`**
  - Adicionado o contrato `DeleteUserAsync(Guid userId, CancellationToken ct = default)` (com implementação padrão na interface para preservar compatibilidade com mocks/fakes).
- **`src/Backend/Modules/Identity/CarWashSaaS.Identity.Infrastructure/IdentityUserRepository.cs`**
  - Implementado `DeleteUserAsync`.
  - Tratados `DuplicateEmail`, `DuplicateUserName` e `DbUpdateException` (corrida concorrente no índice único) retornando `ErrorType.Conflict` (HTTP 409) com mensagem em português.
  - Tradução e agregação de **todos** os erros do ASP.NET Identity para português em vez de retornar apenas `FirstOrDefault()` em inglês.
  - Adicionado rollback automático (`userManager.DeleteAsync(user)`) caso `AddToRoleAsync` falhe após `CreateAsync`.
- **`src/Backend/CarWashSaaS.Api/Program.cs`**
  - Alinhadas as opções de senha do `AddIdentityCore<ApplicationUser>` ao padrão já comunicado em toda a interface (`RequiredLength = 6`, sem exigir símbolo, dígito, maiúscula e minúscula obrigatórios).

### Frontend
- **`src/Frontend/CarWashSaaS.Client.Web/Pages/Home.razor`**
  - Adicionada guarda imediata `if (_isSubmitting) return;` no início de `SubmitHireRequest()` para eliminar disparos duplicados em cliques rápidos ou submissões simultâneas.

### Testes Automatizados
- **`tests/Backend/IntegrationTests/CarWashSaaS.IntegrationTests/TenantOnboardingServiceTests.cs`**
  - Adicionados 3 novos testes de regressão:
    1. `RegisterAsync_WhenUserCreationFails_ShouldNotCreateTenantOrSubscription`: garante que nenhuma falha de usuário cria `Tenant` ou `Subscription`.
    2. `RegisterAsync_WhenCalledRepeatedlyAfterFailures_ShouldCreateOnlySingleTenantOnSuccess`: simula 4 falhas consecutivas seguidas de 1 sucesso e valida que apenas 1 `Tenant`, 1 `Subscription` e 1 usuário existem ao final.
    3. `RegisterAsync_WhenTenantPersistenceThrows_ShouldCompensateByDeletingCreatedUser`: garante que falhas ao persistir o `Tenant` acionam o rollback compensatório do usuário criado.

---

## 3. Impacto

### Integridade de Dados e Backoffice
- **Eliminação de registros órfãos:** Novos cadastros passam a gerar **exatamente 1 registro** de `Tenant`, `TenantSaasSubscription` e `TenantQuotaUsage` por lead, mesmo diante de erros de validação, retentativas ou cliques duplos.
- **Métricas confiáveis:** Os KPIs do backoffice (`/platform/tenants` e `/platform/billing`), como *Total Cadastrados* e *Em Testes (Trial)*, deixam de ser inflados artificialmente por tenants fantasma.

### Experiência do Lead e Conversão
- **Menos atrito no cadastro:** Ao alinhar a política de senha do backend com o que a tela informa ("mínimo 6 caracteres") e traduzir eventuais erros do Identity para português, reduz-se drasticamente o abandono no modal de cadastro.
- **Retentativa limpa em caso de erro transitório:** Com o rollback compensatório, mesmo que ocorra uma falha pontual de banco durante o onboarding, o e-mail do lead não fica preso em um usuário sem tenant.

### Compatibilidade e Riscos
- **Sem breaking changes:** Nenhuma alteração de contrato de API ou schema de banco de dados (não requer migrations).
- **Seguro para Linux/Docker:** A atomicidade foi alcançada via reordenação + rollback compensatório, evitando `TransactionScope` distribuído (MSDTC), que não é suportado entre múltiplos `DbContext`s no Linux.
- **Registros órfãos anteriores:** A correção impede novos duplicados, mas não remove automaticamente dados históricos. Para auditar tenants órfãos já existentes no banco (sem usuário associado), utilize a consulta somente leitura abaixo:

```sql
SELECT t.Id, t.Name, t.Status, t.CreatedAtUtc
FROM tenants.Tenants t
LEFT JOIN identity.AspNetUsers u ON u.TenantId = t.Id
WHERE u.Id IS NULL
ORDER BY t.CreatedAtUtc DESC;
```

---

## 4. Validação

- **Testes de Integração (`TenantOnboardingServiceTests`):** `12/12` aprovados (0 falhas).
- **Build do Frontend (`CarWashSaaS.Client.Web`):** compilado com sucesso (`0 erros`, `0 avisos`).
