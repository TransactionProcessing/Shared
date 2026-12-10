# TransactionProcessing.ConfigurationService

This package loads a service's published configuration from the Transaction Processing hosted configuration API through the standard .NET configuration system.

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddConfigurationService(options =>
{
    options.BaseAddress = new Uri(builder.Configuration["ConfigurationService:BaseAddress"]!);
    options.ServiceId = builder.Configuration["ConfigurationService:ServiceId"]!;
    options.ApiKey = builder.Configuration["ConfigurationService:ApiKey"]!;
});
```

Supply these bootstrap values through deployment configuration. Each deployment environment has its own configuration-service instance. The service ID selects configuration within that instance. The API key is scoped to that service; store it in the deployment secret store. Do not commit real settings or credentials.

The provider makes an initial request while configuration is built and fails startup if that request fails. It polls every five minutes, uses ETags when available, and reloads the configuration root when a published document changes. `IOptionsMonitor<T>` receives the normal .NET change notification. If a later poll fails, the last successfully loaded values stay active and `OnRefreshFailure` receives a safe diagnostic exception. No configuration values or API keys are included in those diagnostics.

The endpoint returns the effective configuration as a JSON object at `GET /api/v1/configuration/{serviceId}`. The provider flattens nested objects and arrays using the standard colon-delimited .NET keys. Register it before or after other providers to control precedence using normal .NET ordering.

The initial configuration request is synchronous because `IConfigurationProvider.Load()` is synchronous. Set `RequestTimeout` and `InitialLoadCancellationToken` if startup needs a bounded wait. Tests and specialized hosts can inject an `HttpClient` and configure `PollInterval`.
