# Docker helper compatibility baseline

Issue [#1632](https://github.com/TransactionProcessing/Shared/issues/1632), part of [#1602](https://github.com/TransactionProcessing/Shared/issues/1602).

## Scope

This inventory covers active subclasses of the shared TestContainers DockerHelper in the workspace. Paths below are relative to the workspace root. Archived implementations and independent helpers, including VoucherRedemptionMobile and the fast UI tests, are outside the shared inheritance contract. The Shared test helpers are included separately.

## Override inventory

The decisions below describe the intended migration. Each consuming repository will need its own change when the shared hooks are available.

| Helper | Overrides and current behavior | Migration decision |
| --- | --- | --- |
| CallbackHandler | Additional variables, startup, subscriptions and required projections | Remove repeated configuration URL and environment defaults when Shared supplies them. Move client and bootstrap setup to a post-start hook. Retain subscription and projection selection. |
| FileProcessor | Additional and common variables, KurrentDB connection string, startup, subscriptions, file processor builder | Remove the pass-through builder. Consolidate common URLs and HTTPS readiness. Compare connection string deadlines before removing the override. Keep clients and subscription selection local. |
| Messaging | Startup groups, startup, messaging and security builders, additional variables, subscriptions | Preserve the separate messaging startup group. Move HTTPS readiness and certificate mounting to Shared. Remove global health toggles after per-service readiness exists. Keep clients and subscriptions local. |
| SecurityService | Additional variables, startup, security builder, subscription no-op, certificate disposal hiding | Remove security builder duplication where defaults match. Preserve legacy grant settings and bootstrap client setup. Replace hidden disposal with owned resource cleanup. |
| SecurityService OpenIdConnect | Container names, startup, security builder, additional variables, subscriptions, certificate disposal hiding | Keep test UI, its certificate material, readiness and hosts file handling as explicit extensions. Move common security settings to Shared. Register the extra container and certificate for cleanup even if post-start setup fails. |
| TransactionProcessor | Additional variables, security, transaction processor and file processor builders, startup, shutdown, subscriptions and projections | Move HTTPS readiness and certificate handling to Shared. Express legacy grants and transaction settings as overrides. Keep test bank setup, clients, projections and subscriptions local. Remove the empty cleanup work after confirming callers. |
| TransactionProcessorACL | ACL, transaction processor and security builders, common and additional variables, connection string, startup and subscriptions | Replace the ACL builder with shared HTTPS mechanics plus its settings. Preserve conditional reporting URL and read model connection string. Keep client setup and subscriptions local. Compare KurrentDB deadline before removing its override. |
| EstateManagementUI | Names, startup, shutdown, UI, reporting and security builders, subscriptions and projections | Keep UI authentication settings and hosts file behavior explicit. Move reporting connection string and common builder mechanics into shared configuration. Preserve local clients and projections. Review fixed ports and certificate behavior before removing security override. |
| EstateReportingAPI | TestDockerHelper supplies a subscription no-op and exposes the configuration container name and SQL port | Keep the no-op. Replace SQL port lookup with the existing GetHostPort API where equivalent. Review whether the exposed name is still needed. |
| TestHosts | Test host builder and subscription no-op. Startup method hides the inherited method and creates a client | Compare read model connection strings and port binding with Shared before removing the builder. Move client setup to a hook. |
| Shared EventStore tests | Startup and shutdown, subscription no-op. Starts secure and insecure KurrentDB with reuse | Preserve multiple instances and reuse. Track each instance independently and clarify network and container ownership. |
| Shared integration tests | TestDockerHelper sets an image and supplies a subscription no-op. Test subclasses override projections and projection creation | Keep the public setters and protected virtual projection methods. Preserve virtual dispatch. |
| TransactionProcessor database tests | Subscription no-op and shared SQL retention on stop | Preserve SQL retention semantics and use the public host port lookup. |

## Shared contract

The public surface includes StartContainersForScenarioRun, StopContainersForScenarioRun, CreateSubscriptions, UseSharedSqlServer, GetHostPort, SetHostPort, GetImageDetails and SetImageDetails. Existing consumers also access public fields and protected container names, ports and resource lists.

Customization points include GetStartupGroups, SetupContainerNames, service builders, SetupTestNetwork, GetSecurityServicePort, GenerateKurrentDbConnectionString, ConfigureKurrentDbSettings, SetConnectionString, GetRequiredProjections, LoadEventStoreProjections, projection creation and status methods, and subscription methods. SetupContainerNames, most service builders, GetCommonEnvironmentVariables and GetAdditionalVariables are public virtual methods. GetStartupGroups, the EstateManagementUI builder and CaptureContainerLogs are protected virtual.

Default startup groups run SQL, configuration service, KurrentDB and subscription service in sequence, then application services in parallel, then EstateManagementUI. Only requested services start. Configuration service seeding follows its startup. Projections and subscriptions follow the groups. Messaging overrides the groups to start messaging ahead of the other application services.

UseSharedSqlServer borrows the fixture network and SQL connection details and excludes SQL from scenario startup. Stop retains services selected by the shared mask. Existing EventStore tests also use container reuse, so service identity alone cannot identify every resource.

## Behavior to preserve or change deliberately

- Additional variables currently use Add for some merges and indexer assignment for others. Duplicate keys can throw. Issue #1634 will define precedence.
- SetImageDetails currently ignores missing entries. SetHostPort stores requested bindings separately from the mapped ports returned by GetHostPort. Issue #1634 will clarify validation and setter behavior.
- SkipHealthChecks is mutable and some builders change it. Issue #1636 will introduce per-service readiness.
- Derived startup methods can fail after Shared returns. Issue #1637 will place post-start hooks inside the shared failure boundary.
- Cleanup must preserve the startup error and retain failed resources. Issue #1638 will define ownership and cleanup retries.
