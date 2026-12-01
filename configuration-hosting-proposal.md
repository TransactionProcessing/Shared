# Configuration Hosting Service Proposal

## Summary

Build a small database-backed service that stores and serves configuration for multiple .NET services. A caller identifies its service by a stable service ID. The service resolves an ordered set of configuration layers, with values in later layers overriding earlier values, and returns the merged result as JSON. Operators manage service registrations and layer contents through a web UI or the same versioned REST API used by automated integration tests.

The host supports one environment. Environment names and environment-specific branching are deliberately outside the initial model.

## Goals

- Provide familiar `appsettings`-style layered overrides.
- Retrieve a service's effective configuration by service ID.
- Edit and inspect configuration through a management UI.
- Read and write configuration through a documented REST API.
- Make integration tests able to create, inspect, update, and clean up configuration deterministically.
- Preserve a revision trail so edits can be reviewed and recovered.

## Proposed architecture

```text
.NET services / integration tests
          |  REST (service ID)
          v
Configuration API -------- Management UI
          |
          v
SQL Server database
```

Use an ASP.NET Core Minimal API host with the repository's existing API defaults for URL versioning, OpenAPI, and Scalar documentation. Host the management UI in the same application initially. Use EF Core with SQL Server, consistent with the repository's existing EF Core SQL Server dependency. Keep storage behind application services so another provider can be considered later without changing the resolution contract.

The runtime read path is stateless: resolve the requested service's active layers from the database, merge them in order, and return the resulting JSON document. Avoid a separate cache in the first release; add caching only if measured read load requires it. This keeps UI/API updates immediately visible to callers.

## Configuration model and merge rules

Shared layers are required in the initial release. A service resolves an ordered list containing zero or more shared layers plus service-specific layers. A starter order could be `shared-baseline`, `service-defaults`, then `service-overrides`; each service can attach shared layers and order all its layers explicitly. Layer names are descriptive, not special behavior. The one environment is implicit and is not part of the request key.

Within a JSON object, keys merge recursively. A value in a later layer replaces the earlier value at the same path. Arrays are replaced as a whole rather than concatenated, matching the predictable replacement behavior expected from standard configuration sources. `null` is a value and replaces an earlier value. Objects replace non-object values and vice versa. Duplicate JSON object keys are rejected when a layer is saved.

Example:

```json
// shared
{ "Logging": { "Level": "Information" }, "Features": { "NewFlow": false } }
// service-overrides
{ "Logging": { "Level": "Debug" }, "Features": { "NewFlow": true } }
// effective result
{ "Logging": { "Level": "Debug" }, "Features": { "NewFlow": true } }
```

Layer order is explicit and persisted, so results do not depend on database return order. The response includes a revision/ETag so consumers can detect a change and avoid unnecessary reloads.

## Persistence

Initial relational model:

| Entity | Important fields | Purpose |
|---|---|---|
| Service | `Id`, `Name`, `IsEnabled`, timestamps | Stable service-ID lookup and UI listing |
| ConfigurationLayer | `Id`, `Scope` (shared/service), `ServiceId` (set for service scope), `Name`, `IsEnabled`, JSON document, revision | Reusable shared or service-specific JSON values |
| ServiceLayer | `ServiceId`, `LayerId`, `Order`, `IsEnabled` | Attaches a shared layer to a service and gives it position in that service's merge order |
| ConfigurationRevision | `Id`, `LayerId`, revision number, JSON snapshot, actor, timestamp, change note | Audit and restore history |

Use SQL Server JSON text storage with validation at the API boundary. Shared layers are first-class records that can be attached to multiple services through `ServiceLayer`; service-specific layers belong to exactly one service. Enforce unique layer names within each scope and service. The UI must clearly show all services affected by a shared-layer edit.

All layer edits, revision creation, and revision increments happen in one database transaction. Optimistic concurrency (ETag/row version) prevents one operator from silently overwriting another's edit.

## REST API

Version routes under `/api/v1` using the existing URL versioning convention.

### Runtime read

- `GET /api/v1/configuration/{serviceId}` — return effective JSON, revision/ETag, and last-modified metadata.
- `GET /api/v1/configuration/{serviceId}/layers` — return layer names, order, enabled state, and revisions for diagnostics.

### Management

- `GET|POST /api/v1/services` — list and register services.
- `GET|PATCH|DELETE /api/v1/services/{serviceId}` — inspect, update, disable, or delete a service (deletion may be restricted when revisions must be retained).
- `GET|PUT /api/v1/services/{serviceId}/layers` — list and replace the service's layer ordering.
- `GET|PUT /api/v1/services/{serviceId}/layers/{layerName}` — read or replace a layer document; require `If-Match` for updates after creation.
- `POST /api/v1/services/{serviceId}/layers/{layerName}/import-preview` — validate an uploaded appsettings JSON file and return a proposed layer document, validation findings, and effective-configuration diff without writing to the database. The caller can commit the reviewed document through the normal `PUT` endpoint with `If-Match`.
- `GET /api/v1/shared-layers` and `GET|PUT /api/v1/shared-layers/{layerName}` — list, create/update, and inspect shared layer documents.
- `PUT|DELETE /api/v1/services/{serviceId}/shared-layers/{layerName}` — attach/detach a shared layer; ordering is configured through the service layer list.
- `GET /api/v1/services/{serviceId}/layers/{layerName}/revisions` — list prior revisions.
- `POST /api/v1/services/{serviceId}/layers/{layerName}/revisions/{revision}/restore` — restore a prior snapshot as a new revision.

Use `application/json` documents directly for layer payloads. Return standard status codes: `404` for unknown/disabled service or layer, `409` for stale concurrency tokens or conflicting names, and `400` with path-specific validation details for invalid JSON or merge limits. Enforce maximum document size, nesting depth, and layer count.

## Management UI

The first UI should support the core operator workflow without becoming a general-purpose editor:

1. Search and select a service by ID/name.
2. View its layers in merge order, with shared layers visibly marked and their attached services inspectable.
3. Edit a layer as JSON with syntax validation and save feedback.
4. Import an `appsettings*.json` file into a selected layer. Validate it and show a preview of the imported values, validation findings, and how the effective configuration changes. Nothing is written to the database until the operator confirms; confirmation commits through the normal revisioned, concurrency-checked save path.
5. Preview the effective merged configuration and show which layer supplies each value.
6. Compare current content with earlier revisions and restore a revision.
7. Create/disable service IDs and reorder or enable layers.

The effective preview is important because it makes override behavior understandable before an operator changes a live value. Show the impact of editing or importing into a shared layer, including affected services, before saving. Import supports standard appsettings JSON documents; environment-specific filenames are accepted as ordinary JSON inputs but do not create environment-specific configuration.

## Security and operations

- Require authentication for both UI and management endpoints using a deployment-specific mechanism for the initial release. Configure the chosen scheme per deployment and enforce it through ASP.NET Core authentication and authorization policies, keeping the application endpoints independent of the identity provider.
- Separate runtime read access from management write access; authorize runtime callers for their service IDs where practical.
- Do not treat service IDs as secrets. Keep credentials, keys, and connection passwords in a secret manager; allow secret references only if a concrete use case is established.
- Record actor, timestamp, and change note for management changes. Do not log full configuration values because they may contain sensitive operational data.
- Apply database migrations as a deployment step and configure connection strings through the host's standard secret mechanism.
- Provide health/readiness endpoints, structured audit logs, and backups for the database.
- Specify consistency as read-after-commit: once a management update succeeds, a subsequent configuration GET returns that revision.

## Integration-test usage

Integration tests should use the REST management API, preferably through a small typed .NET client. Tests create a unique service ID, create or attach a uniquely named shared layer plus service-specific baseline and override layers, assert the effective response and ETag, update a layer with `If-Match`, then detach and delete test data in `finally` cleanup. Fixtures must isolate shared layers by unique names so parallel tests cannot affect one another. The service should expose deterministic error payloads suitable for assertions and OpenAPI definitions for generated or hand-written clients.

## Initial delivery slices

1. **Storage and resolution:** schema/migrations, shared and service-specific layer CRUD and attachment ordering, merge algorithm, effective GET, validation and concurrency.
2. **Management API and contract:** versioned endpoints, OpenAPI, auth policies, audit/revisions, and typed client surface.
3. **Management UI:** service list, ordered layer editor, effective preview, and revision restore.
4. **Operational readiness:** deployment configuration, health checks, database backup guidance, and integration-test fixture example.

## Acceptance criteria

- Given a service with several enabled layers, the effective endpoint returns deterministic recursive object merging in configured order.
- Updating a later layer overrides matching parent values while retaining unrelated parent values; arrays replace, and `null` overrides.
- Different service IDs resolve independently, while shared-layer updates affect every service that references that layer.
- Operators can create a shared layer, attach it to multiple services, position it in each service's order, and detach it without deleting other services' attachments.
- An operator can import an appsettings JSON file, review validation results and the effective-configuration diff, and cancel without database changes; confirming commits it as a new revision subject to concurrency checks.
- Invalid JSON, unknown service IDs, and stale ETags return documented errors.
- Every successful layer change creates an attributable revision that can be inspected and restored.
- An operator can inspect a service's layers and effective result, edit JSON, and restore a revision in the UI.
- An integration test can manage configuration entirely through REST without direct database access.
- No environment parameter or environment-specific layer is required to read or manage configuration.

## Decisions to confirm before implementation

- SQL Server is proposed because it matches the existing repository dependency; confirm the intended deployment database.
- The merge rules above provide predictable JSON behavior; confirm that whole-array replacement is acceptable.
- UI/API authentication is deployment-specific for the initial release; choose and configure the concrete mechanism for each deployment. Keep runtime service authentication separately configurable.
- Decide whether runtime callers use service credentials, workload identity, or network-level trust.
- Shared layers are required from day one; layer attachment and impact visibility are part of the initial API and UI scope.
