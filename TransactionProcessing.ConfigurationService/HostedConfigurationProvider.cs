using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace TransactionProcessing.ConfigurationService;

internal sealed class HostedConfigurationProvider : ConfigurationProvider, IDisposable
{
    private readonly ConfigurationServiceOptions _options;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly CancellationTokenSource _pollCancellation = new();
    private readonly CancellationToken _initialLoadCancellation;
    private string? _etag;
    private Task? _pollTask;
    private int _loaded;
    private int _disposed;

    public HostedConfigurationProvider(ConfigurationServiceOptions options)
    {
        _options = options;
        _httpClient = options.HttpClient ?? new HttpClient();
        _ownsHttpClient = options.HttpClient is null;
        _initialLoadCancellation = options.InitialLoadCancellationToken;
    }

    public override void Load()
    {
        if (Interlocked.Exchange(ref _loaded, 1) != 0)
        {
            return;
        }

        try
        {
            Snapshot snapshot = FetchAsync(null, _initialLoadCancellation).GetAwaiter().GetResult();
            Data = snapshot.Values;
            _etag = snapshot.ETag;

            if (_options.PollInterval != Timeout.InfiniteTimeSpan)
            {
                _pollTask = Task.Run(PollAsync);
            }
        }
        catch (OperationCanceledException) when (_initialLoadCancellation.IsCancellationRequested)
        {
            Dispose();
            throw;
        }
        catch (OperationCanceledException exception)
        {
            Dispose();
            throw CreateStartupException(exception);
        }
        catch (Exception exception)
        {
            Dispose();
            throw CreateStartupException(exception);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _pollCancellation.Cancel();
        _pollCancellation.Dispose();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private async Task PollAsync()
    {
        try
        {
            while (!_pollCancellation.IsCancellationRequested)
            {
                await Task.Delay(_options.PollInterval, _pollCancellation.Token).ConfigureAwait(false);

                try
                {
                    Snapshot snapshot = await FetchAsync(_etag, _pollCancellation.Token).ConfigureAwait(false);
                    if (snapshot.NotModified)
                    {
                        continue;
                    }

                    bool hasChanged = !Data.OrderBy(pair => pair.Key)
                        .SequenceEqual(snapshot.Values.OrderBy(pair => pair.Key));
                    _etag = snapshot.ETag;
                    if (hasChanged)
                    {
                        Data = snapshot.Values;
                        OnReload();
                    }
                }
                catch (OperationCanceledException) when (_pollCancellation.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    try
                    {
                        _options.OnRefreshFailure?.Invoke(CreateRefreshException(exception));
                    }
                    catch
                    {
                        // A diagnostic callback must not stop future refresh attempts.
                    }
                }
            }
        }
        catch (OperationCanceledException) when (_pollCancellation.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task<Snapshot> FetchAsync(string? etag, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeoutCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_options.RequestTimeout != Timeout.InfiniteTimeSpan)
        {
            timeoutCancellation.CancelAfter(_options.RequestTimeout);
        }

        using HttpRequestMessage request = new(HttpMethod.Get, BuildEndpoint());
        request.Headers.TryAddWithoutValidation("X-Configuration-Key", _options.ApiKey);
        if (!string.IsNullOrWhiteSpace(etag) && EntityTagHeaderValue.TryParse(etag, out EntityTagHeaderValue? entityTag))
        {
            request.Headers.IfNoneMatch.Add(entityTag);
        }

        using HttpResponseMessage response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            timeoutCancellation.Token).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            return new Snapshot(new Dictionary<string, string?>(Data, StringComparer.OrdinalIgnoreCase), etag, true);
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Configuration endpoint returned HTTP {(int)response.StatusCode} ({response.StatusCode}).", null, response.StatusCode);
        }

        await using Stream responseStream = await response.Content.ReadAsStreamAsync(timeoutCancellation.Token).ConfigureAwait(false);
        using JsonDocument document = await JsonDocument.ParseAsync(responseStream, cancellationToken: timeoutCancellation.Token).ConfigureAwait(false);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Configuration response must be a JSON object.");
        }

        Dictionary<string, string?> values = new(StringComparer.OrdinalIgnoreCase);
        Flatten(document.RootElement, null, values);
        return new Snapshot(values, response.Headers.ETag?.ToString(), false);
    }

    private Uri BuildEndpoint()
    {
        string baseAddress = _options.BaseAddress!.AbsoluteUri.TrimEnd('/') + "/";
        string relativePath = $"api/v1/configuration/{Uri.EscapeDataString(_options.ServiceId!)}";
        return new Uri(new Uri(baseAddress, UriKind.Absolute), relativePath);
    }

    private InvalidOperationException CreateStartupException(Exception exception) => new(
        $"Could not load hosted configuration for service '{_options.ServiceId}' from '{BuildEndpoint()}'. Check endpoint availability, authentication, and timeout settings.",
        exception);

    private InvalidOperationException CreateRefreshException(Exception exception) => new(
        $"Hosted configuration refresh failed for service '{_options.ServiceId}' at '{BuildEndpoint()}'. The last good configuration remains active.",
        exception);

    private static void Flatten(JsonElement element, string? path, IDictionary<string, string?> values)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    Flatten(property.Value, Join(path, property.Name), values);
                }

                break;
            case JsonValueKind.Array:
                int index = 0;
                foreach (JsonElement item in element.EnumerateArray())
                {
                    Flatten(item, Join(path, index.ToString(System.Globalization.CultureInfo.InvariantCulture)), values);
                    index++;
                }

                break;
            case JsonValueKind.Null:
                if (path is not null)
                {
                    values[path] = null;
                }

                break;
            case JsonValueKind.Undefined:
                break;
            default:
                if (path is not null)
                {
                    values[path] = element.ValueKind == JsonValueKind.String
                        ? element.GetString()
                        : element.ToString();
                }

                break;
        }
    }

    private static string Join(string? path, string segment) => path is null ? segment : $"{path}:{segment}";

    private sealed record Snapshot(Dictionary<string, string?> Values, string? ETag, bool NotModified = false);
}
