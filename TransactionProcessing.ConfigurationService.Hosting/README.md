# Hosted Configuration Service

This ASP.NET Core service stores configuration layers in SQL Server and returns only published snapshots to consuming services. It uses the shared URL versioning and OpenAPI defaults.

## First start

The project uses the standard .NET `appsettings.json` and `appsettings.{Environment}.json` files, which `WebApplication.CreateBuilder` loads by default. The listener URL is configured by the `urls` setting in `appsettings.json`; an environment-specific file or `ASPNETCORE_URLS` can override it. The project copies the appsettings files to build and publish output. Replace placeholders through deployment-provided settings or environment variables before starting the service. Do not commit real credentials, certificate passwords, or connection strings. Every run uses the SQL-backed operator flow, so configure:

- `ConnectionStrings__ConfigurationService` with the SQL Server connection string.
- `Bootstrap__AdminUsername` and `Bootstrap__AdminPassword` for the first operator account.
- `ServiceOptions__KestrelOptions__Path` and `ServiceOptions__KestrelOptions__Password` for a password-protected PFX certificate, or `ServiceOptions__KestrelOptions__Path` and `ServiceOptions__KestrelOptions__KeyPath` for a PEM full chain and separate private key (omit `Password` for PEM).

The service applies database migrations and ensures the bootstrap operator exists before it starts listening. Local development requires the same SQL, bootstrap, and HTTPS certificate settings as deployed runs.

The management UI is built with Razor Pages at /, /Configuration, /SharedConfiguration, /Services, /ApiKeys, /Revisions, and /Audit. Each service has a base layer (`appsettings.json`) followed by a layer for the hosting environment (`appsettings.{Environment}.json`). Shared layers use one global precedence order (`ConfigurationLayer.SortOrder`). Instance and service layers use `SortOrder` within their scope (service layers are scoped to their service). Assignments only connect layers to services and control whether they are enabled. Lower rows override higher rows, and ordering changes remain drafts until publish. Operators can edit and preview the effective configuration, manage shared configuration and API keys, review and restore published revisions, and filter/export audit events. All reads and writes go through the authenticated service API. Saving a layer stores a draft; publishing applies an effective configuration snapshot.

## Database migrations

The hosting service applies pending EF Core migrations at startup. Migrations use the `__ConfigurationServiceMigrationsHistory` table so their history stays separate from other applications that share the SQL Server database. Existing databases created by the earlier `EnsureCreated` setup are detected and baselined without recreating their tables or data; the layer-order compatibility migration then fills in `Layers.SortOrder` if it is missing.

Create a later migration from the repository root with `dotnet ef migrations add <Name> --project TransactionProcessing.ConfigurationService.Hosting --startup-project TransactionProcessing.ConfigurationService.Hosting --context ConfigurationServiceDbContext --output-dir Migrations`. The EF Core tools should match the EF Core runtime version declared in `Directory.Packages.props`.

The initial database schema is created on first start. The bootstrap operator password is PBKDF2-hashed before storage. Configuration documents are stored as plain text in the database as selected for v1; secure database access and backups accordingly.

## Operations

- `GET /api/v1/configuration/{serviceId}` returns the effective JSON with an ETag. Send `X-Configuration-Key` with a key scoped to that service within this instance. Conditional requests with `If-None-Match` return `304`.
- `/` serves a small operator UI. Operators sign in with local accounts; the bootstrap account can create additional operators through the authenticated API.
- The management API supports services, logical service removal and restore, shared/service layers, per-service layer ordering, one-transaction instance publishing, revision listing and restore, API-key issue/revoke, and recent audit records.
- For setup, create services in the UI and enter their base and environment settings directly. Draft edits require a separate publish.

Layer documents must be JSON objects up to 1 MiB. Layers merge recursively in the configured order; arrays replace as a whole, and later `null` values override earlier values. Changes remain drafts until an operator publishes. A publish creates an effective snapshot for every configured service in this service instance.

The runtime API does not log configuration values or API keys. Operator actions record the actor, timestamp, target, and optional change note. Runtime keys are stored as SHA-256 hashes; operator passwords use salted PBKDF2 hashes. The operator UI and runtime API should be served only over HTTPS.

## Consumer provider

See the [provider package README](../TransactionProcessing.ConfigurationService/README.md) for registration and bootstrap settings. The provider's endpoint format matches this service and updates `IConfiguration` and `IOptionsMonitor<T>` after a published snapshot changes.
