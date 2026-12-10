# TransactionProcessing shared libraries

Reusable .NET libraries for transaction-processing services, including logging, serialization, web helpers, Entity Framework support, EventStore integration, result handling, and test infrastructure.

[![Nightly Build](https://github.com/TransactionProcessing/TransactionProcessing.Shared/actions/workflows/nightlybuild.yml/badge.svg)](https://github.com/TransactionProcessing/TransactionProcessing.Shared/actions/workflows/nightlybuild.yml)
[![Release](https://github.com/TransactionProcessing/TransactionProcessing.Shared/actions/workflows/createrelease.yml/badge.svg)](https://github.com/TransactionProcessing/TransactionProcessing.Shared/actions/workflows/createrelease.yml)
[![Codacy Code Quality](https://app.codacy.com/project/badge/Grade/470520d84090465eaaa59b6061882392)](https://app.codacy.com/gh/TransactionProcessing/TransactionProcessing.Shared/dashboard?utm_source=gh&utm_medium=referral&utm_content=&utm_campaign=Badge_grade)
[![Codacy Coverage](https://app.codacy.com/project/badge/Coverage/470520d84090465eaaa59b6061882392)](https://app.codacy.com/gh/TransactionProcessing/TransactionProcessing.Shared/dashboard?utm_source=gh&utm_medium=referral&utm_content=&utm_campaign=Badge_coverage)

## NuGet packages

| Package | Purpose | Version |
|---|---|---|
| `TransactionProcessing.ClientProxyBase` | HTTP client proxy foundations | [![Version](https://img.shields.io/feedz/v/transactionprocessing/nugets/TransactionProcessing.ClientProxyBase.svg?label=Version)](https://feedz.io/portal/org/transactionprocessing/repository/nugets/packages/TransactionProcessing.ClientProxyBase) |
| `TransactionProcessing.Shared` | Common web, serialization, middleware, and EF helpers | [![Version](https://img.shields.io/feedz/v/transactionprocessing/nugets/TransactionProcessing.Shared.svg?label=Version)](https://feedz.io/portal/org/transactionprocessing/repository/nugets/packages/TransactionProcessing.Shared) |
| `TransactionProcessing.Shared.DomainDrivenDesign` | Domain-driven design primitives | [![Version](https://img.shields.io/feedz/v/transactionprocessing/nugets/TransactionProcessing.Shared.DomainDrivenDesign.svg?label=Version)](https://feedz.io/portal/org/transactionprocessing/repository/nugets/packages/TransactionProcessing.Shared.DomainDrivenDesign) |
| `TransactionProcessing.Shared.EventStore` | EventStore/KurrentDB integration | [![Version](https://img.shields.io/feedz/v/transactionprocessing/nugets/TransactionProcessing.Shared.EventStore.svg?label=Version)](https://feedz.io/portal/org/transactionprocessing/repository/nugets/packages/TransactionProcessing.Shared.EventStore) |
| `TransactionProcessing.Shared.IntegrationTesting` | Docker and integration-test helpers | [![Version](https://img.shields.io/feedz/v/transactionprocessing/nugets/TransactionProcessing.Shared.IntegrationTesting.svg?label=Version)](https://feedz.io/portal/org/transactionprocessing/repository/nugets/packages/TransactionProcessing.Shared.IntegrationTesting) |
| `TransactionProcessing.Shared.Logger` | Logging and correlation context | [![Version](https://img.shields.io/feedz/v/transactionprocessing/nugets/TransactionProcessing.Shared.Logger.svg?label=Version)](https://feedz.io/portal/org/transactionprocessing/repository/nugets/packages/TransactionProcessing.Shared.Logger) |
| `TransactionProcessing.ApiDefaults` | Minimal API versioning, OpenAPI, and Scalar defaults | [![Version](https://img.shields.io/feedz/v/transactionprocessing/nugets/TransactionProcessing.ApiDefaults.svg?label=Version)](https://feedz.io/portal/org/transactionprocessing/repository/nugets/packages/TransactionProcessing.ApiDefaults) |
| `TransactionProcessing.CertificateDefaults` | Kestrel HTTPS certificate configuration for PFX or PEM | [![Version](https://img.shields.io/feedz/v/transactionprocessing/nugets/TransactionProcessing.CertificateDefaults.svg?label=Version)](https://feedz.io/portal/org/transactionprocessing/repository/nugets/packages/TransactionProcessing.CertificateDefaults) |
| `TransactionProcessing.ConfigurationService` | Hosted configuration provider with five-minute refresh | [![Version](https://img.shields.io/feedz/v/transactionprocessing/nugets/TransactionProcessing.ConfigurationService.svg?label=Version)](https://feedz.io/portal/org/transactionprocessing/repository/nugets/packages/TransactionProcessing.ConfigurationService) |

## Requirements

- .NET 10 SDK
- Docker Desktop for integration tests
- Access to the configured NuGet feeds

## Installation

Install the package required by your application:

```bash
dotnet add package TransactionProcessing.Shared
```

Other packages can be installed independently depending on the functionality required.

## Key capabilities

- Structured logging and correlation IDs
- Tenant-aware request context
- JSON serialization helpers and naming policies
- ASP.NET Core middleware and result mappings
- Entity Framework Core helpers
- EventStore/KurrentDB integration
- Reusable integration-testing infrastructure
- Shared URL-based API versioning, per-version OpenAPI documents, and Scalar UI (`TransactionProcessing.ApiDefaults`)
- Kestrel HTTPS certificate configuration for PFX or PEM certificate chains (`TransactionProcessing.CertificateDefaults`)
- Hosted configuration loaded through the standard .NET configuration and options APIs (`TransactionProcessing.ConfigurationService`)

## Kestrel certificate defaults

`TransactionProcessing.CertificateDefaults` is an opt-in ASP.NET Core package targeting .NET 11. Install it in a web host:

```bash
dotnet add package TransactionProcessing.CertificateDefaults
```

Enable Kestrel certificate loading in the host:

```csharp
using TransactionProcessing.CertificateDefaults;

builder.WebHost.ConfigureTransactionProcessingHttps();
```

The package reads `ServiceOptions:KestrelOptions`: configure `Path` and `Password` for a password-protected PFX, or `Path` and `KeyPath` for a PEM full chain and separate private key. Keep listener URLs in standard Kestrel or `ASPNETCORE_URLS` configuration. Outbound `AddHttpClient` registrations use normal operating-system certificate trust and hostname validation.

See the [CertificateDefaults package guide](TransactionProcessing.CertificateDefaults/README.md) for secret handling, file permissions, full-chain requirements, restart-based rotation, and the runnable sample.

## Hosted configuration

Install `TransactionProcessing.ConfigurationService` in a consuming .NET service and register it during configuration setup:

```csharp
builder.Configuration.AddConfigurationService(options =>
{
    options.BaseAddress = new Uri(builder.Configuration["ConfigurationService:BaseAddress"]!);
    options.ServiceId = builder.Configuration["ConfigurationService:ServiceId"]!;
    options.ApiKey = builder.Configuration["ConfigurationService:ApiKey"]!;
});
```

Each deployment environment has its own configuration-service endpoint. Keep only these bootstrap settings outside the hosted provider. Supply the API key through a deployment secret store and do not commit real configuration values. The provider loads once at startup, polls published configuration every five minutes, and reloads `IConfiguration` and `IOptionsMonitor<T>` when the ETag changes. See the [provider guide](src/TransactionProcessing.ConfigurationService/README.md) and the [hosted service guide](src/TransactionProcessing.ConfigurationService.Hosting/README.md).

## API defaults sample

`TransactionProcessing.ApiDefaults` is a separate package. It is not referenced by `TransactionProcessing.Shared`, so applications that only consume the non-web shared packages do not gain its ASP.NET Core dependencies.

Install it into an ASP.NET Core Minimal API project:

```bash
dotnet add package TransactionProcessing.ApiDefaults
```

Register the defaults before building the application, then map versioned endpoint groups and enable the shared OpenAPI and Scalar endpoints:

```csharp
using Asp.Versioning;

builder.Services.AddApiDefaults(options => options.Title = "Transaction API");

var app = builder.Build();
app.UseApiDefaults();

var api = app.NewVersionedApi("Transactions");
var transactions = api
    .MapGroup("/api/v{version:apiVersion}/transactions")
    .HasApiVersion(ApiVersions.V1);
transactions.MapGet("/", GetTransactions).MapToApiVersion(ApiVersions.V1);

app.Run();
```

The package serves version-specific OpenAPI documents at `/openapi/v1.json` and the Scalar reference at `/scalar`. The version list is discovered from mapped endpoints; adding another version does not require updating the shared package. Run the complete example with `dotnet run --project TransactionProcessing.ApiDefaults.Sample`.

## UnionResults migration

Use `Results.Ok()` for an empty success and `Results.Ok(value)` for a success with a payload. Both map to HTTP 200 through the ASP.NET Core adapter. Use `TypedResults.Created(...)` for HTTP 201 and `TypedResults.NoContent()` for HTTP 204.

The adapter maps errors by `ErrorType`. Replace code-based status overrides with `UnionResultOptions.Map(ErrorType, statusCode)`. Problem Details clients can branch on `status` and display `title`. The former `code` and `codes` extensions are unavailable. Validation messages are now response-level entries in `errors[""]` because the new error type has no field name.

`Map`, `Bind`, and `Tap` convert callback exceptions to critical errors. `Match` projects the selected case directly to the caller's return type, so exceptions from its callbacks propagate. Task-based operators accept a cancellation token for waiting on the input task. Pass that token to the asynchronous callback too if the callback needs to cancel its own work.

`MapError` and `MapErrorAsync` preserve the error-list case. Every mapped entry must share one category. Mixed-category output throws `ArgumentException`.

## Testing

Run the test suite with:

```bash
dotnet test --solution TransactionProcessing.sln
```

Docker-backed integration tests require a compatible Linux Docker engine.

## Repository structure

The repository is split into focused packages so applications can reference only the shared functionality they need.

- `TransactionProcessing.Shared` — core web, serialization, middleware, and persistence helpers
- `TransactionProcessing.Shared.Logger` — logging and tenant context
- `TransactionProcessing.UnionResults` — C# union-based results and Minimal API Problem Details mapping
- `TransactionProcessing.Shared.EventStore` — EventStore integration
- `TransactionProcessing.Shared.IntegrationTesting` — integration-test infrastructure
- `TransactionProcessing.Shared.Tests` — unit tests for the core shared library

## Contributing

Pull requests should include relevant tests and maintain the project’s coverage expectations.

## License

Add license information here.

## Repository activity

![Repository activity](https://repobeats.axiom.co/api/embed/68c83258ba479c3295325871755c68ccaa0f4647.svg "Repository activity")
