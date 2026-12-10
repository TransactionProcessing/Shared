# Configuration Service production-only design

## Intent

Make `TransactionProcessing.ConfigurationService.Hosting` follow one real service path in every environment. Remove the Review Mode and Fresh Start demo behavior so operator data and changes always use SQL Server and the service API.

## Goals

- Always configure SQL Server, operator authentication, database migrations, bootstrap account setup, health checks, and the configuration API.
- Keep Kestrel HTTPS certificate defaults and the configured listener address/port.
- Remove browser-local sample data and all UI branches that choose between demo storage and production API calls.
- Keep the real layer model for shared, instance, base, and hosting-environment configuration.
- Keep the real save lifecycle: save layer edits as drafts, then publish a snapshot explicitly.
- Remove review-only labels, reset controls, sample content, and documentation.

## Non-goals

- Redesigning the operator UI or removing production pages such as services, shared configuration, API keys, revisions, and audit.
- Changing configuration precedence, API contracts, persistence, or draft/publish semantics.
- Adding a separate demo application.

## Approaches

1. **Remove Review Mode from this host (selected).** Every run uses the SQL-backed production path. This matches the request for production-only code and removes the many conditional save/read paths from the UI.
2. **Move the demo to a separate host.** This preserves a browser-only walkthrough but creates another application and maintenance surface. It is out of scope for this change.

## Design

`Program.cs` will register the database and real operator/API services unconditionally, always protect the operator pages, always map the real health check and configuration API, and always run migrations and bootstrap setup. Review Mode will no longer bypass these steps.

The shared layout will show the authenticated operator and production service status without review/sample labels. The admin script will call the real admin API for all reads and writes; local-storage demo state, fabricated records, sample-only handlers, and Fresh Start empty-state behavior will be removed. Existing production features remain available. Saving remains two explicit actions: save a draft layer, then publish the effective configuration snapshot.

The README and settings template will describe the required SQL connection, bootstrap credentials, and HTTPS certificate configuration. Starting without required production configuration should fail with the existing clear configuration errors.

## Constraints and assumptions

- Local development and UI review now require a SQL Server and a configured HTTPS certificate, in addition to bootstrap credentials.
- Configuration layers continue to model multiple hosting environments; “production-only” means one persistence and UI code path, not removing environment-specific configuration.
- This work is separate from the focused HTTPS startup fix PR and will be developed as a follow-up change.

## Acceptance

- No `ReviewMode` or `FreshStartMode` switches remain in the Configuration Service host, UI, template, or README.
- No review/demo state is read from or written to browser storage.
- Existing production layer draft saves and publishes continue to use the real API.
- Normal startup always requires and uses SQL Server, HTTPS certificate settings, and bootstrap configuration.
