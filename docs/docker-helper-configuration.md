# Docker helper configuration

Shared builders merge environment settings in this order, with later values winning.

1. `GetCommonEnvironmentVariables` supplies common settings where the service uses them.
2. Each builder supplies its service settings.
3. `GetAdditionalVariables` supplies logging and health settings and allows derived helpers to customise them.
4. `AdditionalVariables` supplies scenario values for the selected container type.

Keys are compared without regard to case. Colon and double underscore spellings remain distinct keys in this merge. Use one spelling consistently.

The shared HTTPS builder then sets the environment name, URL and certificate settings required for the integration certificate. Startup also supplies `CONFIG_SERVICE_URL` for application containers. These values are set after the merge. Derived builders that bypass the shared builders remain responsible for their own configuration.

## Images and ports

`SetImageDetails` replaces the image for a supported container type on that helper instance. An unknown type throws `ArgumentOutOfRangeException`. Empty names and names containing whitespace throw `ArgumentException`.

`SetHostPort` accepts a fixed port from 1 to 65535. Passing 0 restores dynamic binding. Other values and unknown container types throw `ArgumentOutOfRangeException`. Shared builders use the requested binding. Derived builders can call `BindHostPort` to use the same behavior.

`GetHostPort` continues to return the mapped port recorded at startup, including 0 for an application service that has not started. It does not return the requested binding.

These rules change duplicate setting handling, which previously sometimes threw, and enable fixed port requests for shared builders beyond SecurityService.

## Container builders

`CreateContainerBuilder` resolves the configured image, names the container, applies its environment and binds its port. SQL and KurrentDB use this method and keep their own settings and mounts.

`CreateApplicationContainerBuilder` also configures HTTPS and mounts the trace folder and integration certificate. Service builders supply their own environment settings and remain virtual. Derived helpers can use either method when extending the shared builders.

## Readiness

The service catalogue supplies the default readiness policy. SQL waits for a connection and query, KurrentDB checks its ping and info endpoints, and application services use HTTPS health checks. SubscriptionService has no readiness check by default.

Derived helpers can override `GetReadinessPolicy(DockerServices service)` to select `None`, `HttpHealth`, `HttpsHealth`, `Sql` or `KurrentDb` for an individual service. Return the base policy for other services. HTTP and HTTPS checks use the health endpoint and require a healthy response.

Set `SkipHealthChecks` before starting a scenario to skip all shared readiness checks. The value is captured at startup. Changes made by a container builder no longer affect that scenario and the original value is restored after startup. Helpers that previously changed the flag inside a builder should move that decision to `GetReadinessPolicy`. Their own post-start waits still run.
