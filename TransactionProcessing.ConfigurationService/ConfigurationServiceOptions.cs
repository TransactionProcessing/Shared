namespace TransactionProcessing.ConfigurationService;

/// <summary>Options for connecting to the hosted configuration service.</summary>
public sealed class ConfigurationServiceOptions
{
    /// <summary>Base address of the hosted configuration API.</summary>
    public Uri? BaseAddress { get; set; }

    /// <summary>Stable service identifier.</summary>
    public string? ServiceId { get; set; }

    /// <summary>Runtime API key scoped to the service.</summary>
    public string? ApiKey { get; set; }

    /// <summary>How often to check for a published configuration. Defaults to five minutes.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Maximum duration of each request. Defaults to thirty seconds.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Cancellation token for the blocking initial configuration request.</summary>
    public CancellationToken InitialLoadCancellationToken { get; set; } = CancellationToken.None;

    /// <summary>Optional client. When omitted, the provider creates and owns its client.</summary>
    public HttpClient? HttpClient { get; set; }

    /// <summary>Optional callback for refresh failures. Diagnostics contain no configuration values or API keys.</summary>
    public Action<Exception>? OnRefreshFailure { get; set; }

    internal void Validate()
    {
        if (BaseAddress is null || !BaseAddress.IsAbsoluteUri || (BaseAddress.Scheme != Uri.UriSchemeHttp && BaseAddress.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("BaseAddress must be an absolute HTTP or HTTPS URI.", nameof(BaseAddress));
        }

        if (string.IsNullOrWhiteSpace(ServiceId))
        {
            throw new ArgumentException("ServiceId is required.", nameof(ServiceId));
        }

        if (string.IsNullOrWhiteSpace(ApiKey))
        {
            throw new ArgumentException("ApiKey is required.", nameof(ApiKey));
        }

        if (PollInterval != Timeout.InfiniteTimeSpan && PollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(PollInterval), "PollInterval must be positive or infinite.");
        }

        if (RequestTimeout <= TimeSpan.Zero && RequestTimeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(RequestTimeout), "RequestTimeout must be positive or infinite.");
        }
    }
}
