using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;

namespace TransactionProcessing.ConfigurationService.Hosting;

public sealed class ContainerConfigurationOptions
{
    public string? FileProcessorContainerName { get; init; }
    public string? SecurityServiceContainerName { get; init; }
    public string? MessagingServiceContainerName { get; init; }
    public string? TransactionProcessorContainerName { get; init; }
    public string? EstateReportingContainerName { get; init; }
    public string? SqlServerContainerName { get; init; }
    public string? KurrentDbContainerName { get; init; }
    public string? TestHostContainerName { get; init; }
    public string? SqlUsername { get; init; }
    public string? SqlPassword { get; init; }
}

public sealed class ContainerConfigurationTransformer
{
    private static readonly HashSet<string> OperatorAddressPropertyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Url", "Uri", "Host", "Hostname", "Address", "Endpoint", "BaseUrl", "BaseUri", "BaseAddress"
    };

    private readonly ContainerConfigurationOptions options;

    public ContainerConfigurationTransformer(ContainerConfigurationOptions options) => this.options = options;

    public string Transform(string json)
    {
        JsonNode? root = JsonNode.Parse(json);
        if (root is not JsonObject configuration)
        {
            return json;
        }

        this.TransformAppSettings(configuration);
        this.TransformConnectionStrings(configuration);
        this.TransformEventStoreConnection(configuration);
        this.TransformOperatorConfiguration(configuration);

        return configuration.ToJsonString();
    }

    private void TransformAppSettings(JsonObject configuration)
    {
        JsonObject? appSettings = configuration["AppSettings"] as JsonObject;
        this.ReplaceUrlProperty(appSettings, "FileProcessorApi", this.options.FileProcessorContainerName);
        this.ReplaceUrlProperty(appSettings, "SecurityService", this.options.SecurityServiceContainerName);
        this.ReplaceUrlProperty(appSettings, "MessagingServiceApi", this.options.MessagingServiceContainerName);
        this.ReplaceUrlProperty(appSettings, "TransactionProcessorApi", this.options.TransactionProcessorContainerName);
        this.ReplaceUrlProperty(appSettings, "EstateReportingApi", this.options.EstateReportingContainerName);

        string? securityService = appSettings?["SecurityService"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(securityService) || string.IsNullOrWhiteSpace(this.options.SecurityServiceContainerName))
        {
            return;
        }

        SetString(configuration["SecurityConfiguration"] as JsonObject, "Authority", securityService);
        SetString(configuration["ServiceOptions"] as JsonObject, "PublicOrigin", securityService);
        SetString(configuration["ServiceOptions"] as JsonObject, "IssuerUrl", securityService);
    }

    private void TransformConnectionStrings(JsonObject configuration)
    {
        if (configuration["ConnectionStrings"] is not JsonObject connectionStrings)
        {
            return;
        }

        foreach (KeyValuePair<string, JsonNode?> item in connectionStrings.ToList())
        {
            if (item.Value is JsonValue value && value.TryGetValue(out string? connectionString)
                && !string.IsNullOrWhiteSpace(connectionString))
            {
                connectionStrings[item.Key] = this.TransformSqlConnectionString(connectionString);
            }
        }
    }

    private void TransformEventStoreConnection(JsonObject configuration)
    {
        if (configuration["EventStoreSettings"] is JsonObject eventStoreSettings
            && eventStoreSettings["ConnectionString"] is JsonValue eventStoreValue
            && eventStoreValue.TryGetValue(out string? connectionString)
            && !string.IsNullOrWhiteSpace(connectionString))
        {
            eventStoreSettings["ConnectionString"] = ReplaceUriHost(connectionString, this.options.KurrentDbContainerName);
        }
    }

    private void TransformOperatorConfiguration(JsonObject configuration)
    {
        if (configuration["OperatorConfiguration"] is JsonNode operatorConfiguration
            && !string.IsNullOrWhiteSpace(this.options.TestHostContainerName))
        {
            ReplaceOperatorHosts(operatorConfiguration, this.options.TestHostContainerName);
        }
    }

    private string TransformSqlConnectionString(string connectionString)
    {
        try
        {
            SqlConnectionStringBuilder builder = new(connectionString);
            if (!string.IsNullOrWhiteSpace(this.options.SqlServerContainerName))
            {
                builder.DataSource = ReplaceSqlDataSourceHost(builder.DataSource, this.options.SqlServerContainerName);
            }

            if (!string.IsNullOrWhiteSpace(this.options.SqlUsername))
            {
                builder.UserID = this.options.SqlUsername;
            }

            if (!string.IsNullOrWhiteSpace(this.options.SqlPassword))
            {
                builder.Password = this.options.SqlPassword;
            }

            return builder.ConnectionString;
        }
        catch (ArgumentException)
        {
            return connectionString;
        }
    }

    private static string ReplaceSqlDataSourceHost(string dataSource, string containerName)
    {
        int prefixLength = dataSource.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase) ? 4 : 0;
        int hostEnd = dataSource.IndexOfAny(['\\', ','], prefixLength);
        if (hostEnd < 0)
        {
            hostEnd = dataSource.Length;
        }

        string host = dataSource[prefixLength..hostEnd].Trim('[', ']');
        if (IPAddress.TryParse(host, out _) || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return dataSource[..prefixLength] + containerName + dataSource[hostEnd..];
        }

        return dataSource;
    }

    private void ReplaceUrlProperty(JsonObject? section, string propertyName, string? containerName)
    {
        if (section?[propertyName] is JsonValue value && value.TryGetValue(out string? url)
            && !string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(containerName))
        {
            section[propertyName] = ReplaceUriHost(url, containerName);
        }
    }

    private static string ReplaceUriHost(string value, string? containerName)
    {
        if (string.IsNullOrWhiteSpace(containerName) || !Uri.TryCreate(value, UriKind.Absolute, out Uri? uri))
        {
            return value;
        }

        if (!IPAddress.TryParse(uri.Host, out _) && !string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        UriBuilder builder = new(uri) { Host = containerName };
        string originalAuthority = uri.GetLeftPart(UriPartial.Authority);
        int authorityStart = value.IndexOf(originalAuthority, StringComparison.OrdinalIgnoreCase);
        if (authorityStart < 0)
        {
            return value;
        }

        string replacementAuthority = builder.Uri.GetLeftPart(UriPartial.Authority);
        return value[..authorityStart] + replacementAuthority + value[(authorityStart + originalAuthority.Length)..];
    }

    private static void ReplaceOperatorHosts(JsonNode node, string containerName, bool replaceAddressArrayValues = false)
    {
        if (node is JsonObject obj)
        {
            ReplaceOperatorObjectHosts(obj, containerName);
        }
        else if (node is JsonArray array)
        {
            ReplaceOperatorArrayHosts(array, containerName, replaceAddressArrayValues);
        }
    }

    private static void ReplaceOperatorObjectHosts(JsonObject obj, string containerName)
    {
        foreach (KeyValuePair<string, JsonNode?> item in obj.ToList())
        {
            bool isAddressProperty = OperatorAddressPropertyNames.Contains(item.Key);
            if (item.Value is JsonValue value && value.TryGetValue(out string? text) && text is not null)
            {
                if (isAddressProperty)
                {
                    obj[item.Key] = ReplaceOperatorAddress(text, containerName);
                }

                continue;
            }

            if (item.Value is not null)
            {
                ReplaceOperatorHosts(item.Value, containerName, isAddressProperty);
            }
        }
    }

    private static void ReplaceOperatorArrayHosts(JsonArray array, string containerName, bool replaceAddressValues)
    {
        for (int index = 0; index < array.Count; index++)
        {
            if (array[index] is JsonValue value && value.TryGetValue(out string? text) && text is not null)
            {
                if (replaceAddressValues)
                {
                    array[index] = ReplaceOperatorAddress(text, containerName);
                }

                continue;
            }

            if (array[index] is JsonNode child)
            {
                ReplaceOperatorHosts(child, containerName, replaceAddressValues);
            }
        }
    }

    private static string ReplaceOperatorAddress(string value, string containerName)
    {
        if (IPAddress.TryParse(value, out _))
        {
            return containerName;
        }

        string replacedUrl = ReplaceUriHost(value, containerName);
        if (!string.Equals(replacedUrl, value, StringComparison.Ordinal))
        {
            return replacedUrl;
        }

        const string TcpPrefix = "tcp://";
        string candidate = TcpPrefix + value;
        string replacedAddress = ReplaceUriHost(candidate, containerName);
        return string.Equals(replacedAddress, candidate, StringComparison.Ordinal)
            ? value
            : replacedAddress[TcpPrefix.Length..];
    }

    private static void SetString(JsonObject? section, string key, string value)
    {
        if (section is not null && section.ContainsKey(key))
        {
            section[key] = value;
        }
    }
}
