# Certificate defaults sample

This host demonstrates the shared Kestrel HTTPS package and standard outbound client registration.

Set the following values through the environment or deployment secret provider before starting:

- ASPNETCORE_URLS=https://0.0.0.0:8443
- ServiceOptions__KestrelOptions__Path to the mounted PFX or PEM full chain
- ServiceOptions__KestrelOptions__Password for PFX only
- ServiceOptions__KestrelOptions__KeyPath for PEM only
- SecurityService__BaseAddress to the HTTPS service URL

For Windows, restrict the certificate file ACL to the service identity. For Docker or another container host, mount the PFX/fullchain and key as read-only secrets and grant the process access. Keep the PFX password in the host's secret provider.

To enable expiry-based rotation, set the following environment values.

- `ServiceOptions__KestrelOptions__ReloadEnabled=true`
- `ServiceOptions__KestrelOptions__ReloadBeforeExpiry=01:00:00`
- `ASPNETCORE_URLS=https://0.0.0.0:8443`

Renew externally and atomically replace the PFX or switch the PEM directory symlink. The sample checks every five seconds once the active certificate is within one hour of expiry. Watch the logs for success or failure. An updated password requires a configuration provider that refreshes in the running process.

Without opt-in, restart the sample to load new files. Use HTTP/1.1 or HTTP/2 for live rotation. HTTP/3 is unsupported with this callback. See the package guide for expiry and trust considerations.
