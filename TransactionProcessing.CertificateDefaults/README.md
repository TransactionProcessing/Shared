# TransactionProcessing.CertificateDefaults

Shared Kestrel HTTPS certificate configuration for Transaction Processing ASP.NET Core services targeting .NET 11.

## Setup

Install the package, configure the certificate through the deployment configuration provider, and enable the Kestrel extension:

~~~csharp
using TransactionProcessing.CertificateDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureTransactionProcessingHttps();

builder.Services.AddHttpClient("SecurityService", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["SecurityService:BaseAddress"]!);
});

var app = builder.Build();
app.MapGet("/health", () => Results.Ok());
app.Run();
~~~

The extension reads ServiceOptions:KestrelOptions:

| Configuration key | PFX | PEM |
| --- | --- | --- |
| Path | Password-protected PFX path | Full chain PEM path (leaf first, followed by intermediates) |
| Password | Required PFX password | Omit |
| KeyPath | Omit | Separate PEM private-key path |

Configure listener URLs through ASPNETCORE_URLS or Kestrel endpoint configuration. The extension fails startup if certificate configuration is missing or invalid.

## Secret handling

Use a deployment secret provider for the PFX password. The default .NET environment configuration maps ServiceOptions__KestrelOptions__Password to the password key. Mount certificate files read-only and grant access only to the service identity. PEM private keys must be unencrypted and protected by operating-system file permissions. Do not commit credentials, certificates, or private keys.

PFX files must contain exactly one certificate with a private key and include any intermediate certificates that the server must present. PEM files must contain the leaf certificate first and the intermediate certificates after it; KeyPath must identify the leaf's matching private key. Do not append the root certificate to the served chain.

## Outbound clients and trust

Use ordinary IHttpClientFactory registration, such as AddHttpClient. The client uses the operating system's certificate trust and hostname validation. Install the issuing CA root in the host or container trust store before connecting. Do not set ServerCertificateCustomValidationCallback to bypass validation.

## Rotation

Live rotation is opt-in. Add these settings under `ServiceOptions:KestrelOptions`.

~~~json
{
  "ReloadEnabled": true,
  "ReloadBeforeExpiry": "01:00:00"
}
~~~

`ReloadEnabled` defaults to `false`. `ReloadBeforeExpiry` is a positive .NET time span and defaults to one hour. Existing `Path`, `Password` and `KeyPath` settings are unchanged.

When the active certificate enters the expiry window, the service checks the configured files every five seconds. It accepts a currently valid certificate with a matching private key, a verified supplied chain and a later expiry. Identical copies of an intermediate certificate are collapsed before chain validation. Distinct certificates with the same issuer subject remain subject to ambiguity checks. File changes outside the window are ignored. Failed attempts retain the active certificate and retry, including after expiry. Once a replacement is accepted, the next window is based on its expiry.

Renew certificates externally and mount the replacement at the configured paths. Atomically replace the PFX, or switch a directory symlink containing both the PEM full chain and key. If the PFX password changes, update the configuration provider before or alongside the file replacement. The provider must support refreshing its value in the running process. Environment variables generally require a restart to change.

Monitor reload warnings and certificate expiry. If no valid renewal arrives before expiry, new client handshakes can fail certificate validation. Existing connections remain usable. TLS session resumption can retain the authentication state of an earlier session.

For deployment verification, compare the certificate presented on a fresh TLS connection with the configured PFX leaf after the expiry window begins. Check for the successful rotation log and verify the chain from a client with the issuing root installed. A successful renewal log alone does not establish that Kestrel has switched certificates. On Windows, Schannel can require intermediate certificates in the certificate store to send the full chain. The .NET certificate context attempts to add intermediates to the store, which can be limited by service identity permissions. Verify this under the actual service identity.

Rotation applies to Kestrel's shared HTTPS defaults over HTTP/1.1 and HTTP/2. Explicit endpoint certificates retain their own configuration. HTTP/3 does not support the `OnAuthenticate` callback used for rotation. Configure endpoints to use HTTP/1.1 or HTTP/2 when enabling rotation. Platform TLS and key-storage support also depends on the host OS.

A minimal runnable host is in TransactionProcessing.CertificateDefaults.Sample.
