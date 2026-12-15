using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TransactionProcessing.CertificateDefaults.Internal;

internal sealed class CertificateReloadService(
    KestrelCertificateSet certificates,
    TimeProvider clock,
    ILogger<CertificateReloadService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                DateTimeOffset now = clock.GetUtcNow();
                if (certificates.IsDue(now))
                {
                    certificates.TryReloadIfDue(now, logger);
                    await Task.Delay(TimeSpan.FromSeconds(5), clock, stoppingToken);
                }
                else
                {
                    TimeSpan delay = certificates.Expires - certificates.ReloadBeforeExpiry - now;
                    // Bound the delay so long-lived certificates and clock adjustments are handled.
                    await Task.Delay(delay < TimeSpan.FromDays(1) ? delay : TimeSpan.FromDays(1), clock, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown cancels the pending delay.
        }
    }
}
