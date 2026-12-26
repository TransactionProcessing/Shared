# Docker helper compatibility

This is the compatibility guide for the shared `DockerHelper` in `TransactionProcessing.Shared.IntegrationTesting`. It records the decisions for [#1642](https://github.com/TransactionProcessing/Shared/issues/1642) and the [#1602](https://github.com/TransactionProcessing/Shared/issues/1602) refactor. See [configuration](docker-helper-configuration.md) for the merge rules and builder settings.

## Override surface

| Need | Extension point |
| --- | --- |
| Configure a service | Override the relevant `Setup…Container` method and call the base implementation when its builder is sufficient. Use `GetAdditionalVariables` for service settings and `GetCommonEnvironmentVariables` for shared settings. Preserve base values when adding settings. |
| Change startup order | Override `GetStartupGroups`. Groups run in order and services within a group start concurrently. Include every requested service that should start. |
| Select readiness | Override `GetReadinessPolicy` for a service and delegate other services to the base implementation. Use `UseHttpsForTestHost` for the TestHosts transport and matching operator URLs. |
| Configure KurrentDB | Override `KurrentDbConnectionDeadlineMilliseconds` for a deadline. Keep `GenerateKurrentDbConnectionString` or `ConfigureKurrentDbSettings` overrides only when the connection settings require further changes. |
| Configure SQL | Override `SetConnectionString` for a scenario that needs a different database name or connection string. Pass a `SqlServerTestRunFixture` to share SQL. |
| Select projections and subscriptions | Override `GetRequiredProjections`, projection file or creation methods when needed. Implement `CreateSubscriptions` for the scenario, returning a completed task when none are required. |
| Run scenario setup and teardown | Override `OnScenarioStarted` and `OnScenarioStopping` for work that belongs inside the shared lifecycle. |
| Add a container outside the service catalogue | Call `StartExtensionContainer` from `OnScenarioStarted` with its networks and readiness callback. The helper registers it before starting it. |

The public start and stop methods remain virtual for compatibility. New helpers should use the hooks when possible so startup failures pass through shared cleanup. Keep local clients, bootstrap credentials, grants and subscription selection in the consuming helper.

## Lifecycle and ownership

Startup validates the requested services, sets names and creates or borrows the network. It runs the startup groups in order, waiting for each group's readiness checks. Configuration Service is seeded after it starts. Shared then loads projections, creates subscriptions and calls `OnScenarioStarted`. Startup cancellation is passed to the hook. If startup fails, Shared attempts cleanup and preserves both errors if cleanup also fails.

Stop calls `OnScenarioStopping` once before container cleanup with a non cancelled token. Cleanup continues if the hook fails. Owned containers are cleaned up in reverse registration order. A service retained by the shared service mask keeps its network and certificate alive until the final stop. Extensions registered with `DockerServices.None` are cleaned up even when services are retained.

Borrowed resources are never deleted by Shared. The external owner must release the helper's reference with `ReleaseBorrowedContainer` or `ReleaseBorrowedNetwork` when appropriate. The SQL fixture owns its container and network and must be disposed by its caller. Failed cleanup remains tracked for a subsequent stop. Certificate disposal is refused while tracked resources still need it.

## Examples

Use a service override to add settings while keeping the shared defaults.

```csharp
public override Dictionary<String, String> GetAdditionalVariables(ContainerType type)
{
    Dictionary<String, String> variables = base.GetAdditionalVariables(type);
    if (type == ContainerType.CallbackHandler)
        variables["Feature:Enabled"] = "true";
    return variables;
}
```

For an additional UI container, use the startup hook to register it and supply its own readiness check. The abstract methods below represent the UI specific builder and check supplied by the consuming helper.

```csharp
protected abstract ContainerBuilder BuildTestUi();
protected abstract Task WaitForTestUi(IContainer container, CancellationToken token);

protected override async Task OnScenarioStarted(
    String scenarioName, DockerServices services, CancellationToken cancellationToken)
{
    await StartExtensionContainer(
        BuildTestUi, TestNetworks, WaitForTestUi, cancellationToken);
}
```

## Intentional changes

- Environment layers use the documented precedence and return a new dictionary. Keys compare without regard to case, but colon and double underscore spellings remain distinct.
- Image and port setters validate inputs. A port of zero restores dynamic binding. `GetHostPort` returns the mapped port after startup.
- Readiness is selected per service. The legacy skip flag is captured at startup, so changing it inside a builder no longer changes the running scenario.
- TestHosts transport controls its listener, readiness and the default operator URLs. KurrentDB connection deadlines can be configured without replacing the connection string.
- Startup and cleanup failures preserve their error context. Shared retains resources whose cleanup failed so cleanup can be retried.

## Migration results

Shared changes are in [#1655](https://github.com/TransactionProcessing/Shared/pull/1655) and [#1656](https://github.com/TransactionProcessing/Shared/pull/1656). Consumer changes are made in their own repositories. The decisions below reflect the consumer implementations reviewed on their main branches during this migration. A pending consumer change is separate from availability of the Shared hook.

| Helper | Result and reason for remaining overrides |
| --- | --- |
| TestHosts | Shared supports HTTP and HTTPS, including the AgencyBanking read model connection string. Consumer client creation and subscription no-op remain local. |
| CallbackHandler | Shared supplies common settings and lifecycle hooks. Keep client bootstrap, subscriptions and required projections in the consumer. |
| FileProcessor | Shared supplies the builder and configurable KurrentDB deadline. Keep client setup and subscription selection; compare the existing deadline before removing its override. |
| SecurityService | Keep legacy grant settings and bootstrap client setup. Use the shared HTTPS builder and certificate lifetime where settings match. |
| Messaging | Keep the startup group that starts Messaging before dependent services and its subscriptions. Use per service readiness in place of changing the global skip flag. |
| TransactionProcessor | Keep test bank setup, legacy grants, clients, projections and subscriptions. Shared supplies HTTPS builders and cleanup. |
| TransactionProcessorACL | Keep ACL settings, conditional reporting URL, read model connection string and subscriptions. Compare KurrentDB deadlines before removing the connection string override. |
| EstateManagementUI | Keep UI authentication, hosts file handling, clients and projections. Preserve required fixed ports and check certificate settings before removing service builders. |
| EstateReportingAPI | Keep the subscription no-op and configuration name if callers require it. Use `GetHostPort` for the mapped SQL port. |
| SecurityService OpenIdConnect | Use the extension hook for the Test UI and its readiness check. Keep UI certificate and hosts file handling local and include cleanup in the stopping hook. |
| Shared EventStore tests | Migrated in #1656. The helper starts separate secure and insecure KurrentDB extensions and retains them for fixture reuse until teardown. |
| Shared integration tests | Keep local image selection and projection overrides. The shared setters and virtual projection methods remain available. |
| TransactionProcessor database tests | Keep the subscription no-op and caller owned SQL fixture. Use the mapped host port API. |

## Focused coverage

The Docker-free unit tests cover service mapping and virtual builder dispatch in `DockerServiceCatalogTests`, configuration precedence and validation in `DockerConfigurationTests` and `DockerHelperCompatibilityTests`, builder settings in `DockerContainerBuilderTests`, and readiness selection in `DockerReadinessTests`. `DockerLifecycleHookTests` covers ordering, cancellation and hook failures. `DockerResourceOwnershipTests` covers retained and borrowed resources, cleanup retries and preservation of startup errors. `DockerHelperStartupPlanTests` covers startup groups, shared SQL and projection failures.

Consumer Docker scenarios still need to run against the released Shared package when each consumer migrates.

## Shared SQL Server fixture

`NewDockerHelper` accepts an optional `SqlServerTestRunFixture`. Derived helpers can forward it through their constructor:

```csharp
public MyDockerHelper(SqlServerTestRunFixture? sharedSql = null) : base(sharedSql) { }
```

Start the fixture once at test-run scope with `SqlServerTestRunFixture.StartAsync()` and dispose it after all scenarios finish. Pass the same instance to each helper. When SQL is requested, the helper uses the fixture's SQL container and network, and gives each scenario its own database names. Scenario cleanup drops its tracked databases after stopping its containers. The fixture owns the SQL container and network.

Omitting the fixture retains the per-scenario SQL container. Helpers that override `StartContainersForScenarioRun` need to implement the shared-fixture behavior if they bypass the base implementation. The Reqnroll hooks in the integration-test project demonstrate the run lifecycle.
