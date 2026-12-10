using Microsoft.Extensions.Configuration;

namespace TransactionProcessing.ConfigurationService;

/// <summary>Configuration builder extensions for the hosted configuration service.</summary>
public static class ConfigurationServiceExtensions
{
    /// <summary>Adds the hosted configuration provider.</summary>
    public static IConfigurationBuilder AddConfigurationService(this IConfigurationBuilder builder,
                                                                Action<ConfigurationServiceOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        ConfigurationServiceOptions options = new();
        configure(options);
        options.Validate();
        builder.Add(new ConfigurationServiceSource(options));
        return builder;
    }
}

