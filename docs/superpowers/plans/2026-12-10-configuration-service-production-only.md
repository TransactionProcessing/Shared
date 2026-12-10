# Configuration Service Production-Only Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Remove Review Mode and Fresh Start so the Configuration Service uses one SQL-backed, authenticated production flow for every run.

**Architecture:** Make host registration and startup production-only, simplify the operator shell to reflect an authenticated service session, and make each UI operation use the existing admin API. Preserve environment layers and the draft-save-then-publish lifecycle.

**Tech Stack:** .NET 11 ASP.NET Core, EF Core, Razor Pages, JavaScript, SQL Server.

**Spec:** `docs/superpowers/specs/2026-12-10-configuration-service-production-only-design.md`

## Global Constraints

- Keep the existing `https://*:9300` listener and shared Kestrel certificate defaults.
- Preserve real shared, instance, base, and hosting-environment configuration layers.
- Preserve saving a layer as a draft and publishing an effective snapshot as separate actions.
- Every host run requires SQL Server, HTTPS certificate settings, and bootstrap credentials.
- Do not change the Configuration Service API contract or persistence model.

## Review Focus

- Missing SQL connection string must fail through the existing explicit startup configuration error.
- Missing or invalid HTTPS certificate configuration must fail through the shared certificate helper's actionable errors.
- Unauthenticated operator requests must still be redirected to login or return 401 for API requests.
- Draft saves must call the layer save API; publishing must remain an explicit separate API operation.
- Empty databases must still migrate and bootstrap before serving operator workflows.

---

### Task 1: Make host startup production-only

**Files:**
- Modify: `TransactionProcessing.ConfigurationService.Hosting/Program.cs`

**Interfaces:**
- Consumes: `ConfigurationServiceDbContext`, `ConfigurationDatabaseMigrator`, `OperatorBootstrapper`, `MapConfigurationApi`, and `ConfigureTransactionProcessingHttps` as currently defined.
- Produces: one unconditional SQL-backed host startup path.

- [x] Remove the `ReviewMode` configuration read and conditional service registration.
- [x] Always register SQL Server and `ConfigurationOperations`, always protect the operator pages, and always configure authenticated `MapRazorPages`/API behavior.
- [x] Replace the review-mode health response with the existing database readiness check; always map the configuration API.
- [x] Run database migration and bootstrap setup unconditionally before `RunAsync`.
- [x] Keep `ConfigureTransactionProcessingHttps()` immediately after builder creation.
- [x] Review `Program.cs` to confirm there is no review-mode branch and required config failures remain actionable.

### Task 2: Remove browser-only UI paths

**Files:**
- Modify: `TransactionProcessing.ConfigurationService.Hosting/Pages/Shared/_Layout.cshtml`
- Modify: `TransactionProcessing.ConfigurationService.Hosting/wwwroot/admin-ui.js`
- Modify: `TransactionProcessing.ConfigurationService.Hosting/wwwroot/configuration-admin.css`
- Modify other hosting Razor pages only where they contain review-only labels or controls.

**Interfaces:**
- Consumes: the existing authenticated `/api/v1/admin/*` endpoints.
- Produces: UI reads and writes always backed by the real service API.

- [x] Remove `ReviewMode`/`FreshStartMode` data attributes and review/sample identity, labels, footer status, and reset controls from the shared layout.
- [x] Remove local-storage demo state, canned services/layers, sample audit/revision/key data, and Fresh Start empty-demo handling from `admin-ui.js`.
- [x] Remove mode conditionals from services, configuration, shared layers, publishing, audit, revisions, and API-key operations; call the existing real API paths directly.
- [x] Preserve environment-specific layer display and existing draft save, discard, preview, and publish behavior.
- [x] Remove the Fresh Start-only CSS and any review-only markup or copy.
- [x] Search the hosting project for `ReviewMode`, `FreshStartMode`, sample-only text, and review-state `localStorage`; no matches remain.

### Task 3: Update operating documentation and verify

**Files:**
- Modify: `TransactionProcessing.ConfigurationService.Hosting/README.md`
- Modify: `TransactionProcessing.ConfigurationService.Hosting/appsettings.template.json`
- Verify: hosting project build.

**Interfaces:**
- Consumes: required SQL, bootstrap, and HTTPS certificate settings.
- Produces: accurate production-only setup and operations instructions.

- [x] Remove Development Review Mode, Fresh Start, and browser-only walkthrough instructions.
- [x] Document that every run requires SQL Server, bootstrap credentials, and the certificate path plus PFX password or PEM key path.
- [x] Add deployment-supplied HTTPS certificate setting placeholders to the template without adding secrets.
- [x] Run `dotnet build TransactionProcessing.ConfigurationService.Hosting/TransactionProcessing.ConfigurationService.Hosting.csproj --no-restore --disable-build-servers`; it succeeded with three existing package/API versioning warnings and zero errors when run outside sandbox restrictions.
- [x] Review the final diff against the design and confirm the HTTPS PR's listener and certificate setup are preserved.
