namespace TransactionProcessing.Shared.Extensions;

using General;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting.Internal;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

/// <summary>
/// 
/// </summary>
public static class ConfigurationRootExtensions
{
    /// <summary>
    /// Logs the configuration.
    /// </summary>
    /// <param name="configurationBuilder">The configuration builder.</param>
    /// <param name="loggerAction">The logger action.</param>
    public static void LogConfiguration(this IConfigurationRoot configurationBuilder,
                                        Action<String> loggerAction)
    {
        if (loggerAction == null)
            throw new ArgumentNullException(nameof(loggerAction));

        IEnumerable<IConfigurationSection> sections = configurationBuilder.GetChildren();
        foreach (IConfigurationSection configurationSection in sections)
        {
            ConfigurationRootExtensions.LogConfigurationSettings(configurationSection, loggerAction);
        }
    }

    /// <summary>
    /// Logs the configuration settings.
    /// </summary>
    /// <param name="configSection">The configuration section.</param>
    /// <param name="loggerAction">The logger action.</param>
    private static void LogConfigurationSettings(IConfigurationSection configSection, Action<String> loggerAction)
    {
        IEnumerable<IConfigurationSection> children = configSection.GetChildren();

        if (children.Any())
        {
            loggerAction(string.Empty);
            loggerAction($"Configuration Section: {configSection.Key}");
            foreach (IConfigurationSection c in children)
            {
                if (c.Value == null)
                {
                    IEnumerable<KeyValuePair<String, String>> g = c.AsEnumerable().Where(k => k.Value!= null);
                    String stringToRemoveFromKey = $"{configSection.Key}:{c.Key}:";
                    loggerAction($"\tConfiguration Section: {configSection.Key}:{c.Key}");
                    foreach (KeyValuePair<String, String> keyValuePair in g)
                    {
                        loggerAction($"\t\tKey: {keyValuePair.Key.Replace(stringToRemoveFromKey,"")}  Value: [REDACTED]");
                    }
                        
                }
                else
                {
                    loggerAction($"\tKey: {c.Key}  Value: [REDACTED]");
                }
                    
            }
        }
    }

    public static IReadOnlySet<IConfigurationProvider> TrackConfigurationProviders(
        this ConfigurationManager configuration,
        Action<ConfigurationManager> configure) {
        IConfigurationRoot root = configuration;
        HashSet<IConfigurationProvider> existingProviders = root.Providers.ToHashSet();

        configure(configuration);

        return root.Providers
                   .Where(provider => !existingProviders.Contains(provider))
                   .ToHashSet();
    }
}

public static class ConfigurationEndpointExtensions {
    public static RouteHandlerBuilder MapConfigurationEndpoint(
        this IEndpointRouteBuilder endpoints,
        IEnumerable<IConfigurationProvider> trackedProviders,
        String route = "/configuration") {
        HashSet<IConfigurationProvider> tracked = trackedProviders.ToHashSet();

        return endpoints.MapGet(route, (IConfiguration configuration, HttpContext context) => {
            context.Response.Headers.CacheControl = "no-store";

            if (configuration is not IConfigurationRoot root) {
                return Results.Problem("The application configuration root is unavailable.");
            }

            IConfigurationProvider[] providers = root.Providers.Reverse().ToArray();

            IEnumerable<KeyValuePair<String, String>> settings = root
                                                                 .AsEnumerable()
                                                                 .Where(setting => {
                                                                     IConfigurationProvider winningProvider = providers.FirstOrDefault(
                                                                         provider => provider.TryGet(setting.Key, out _));

                                                                     return winningProvider is not null && tracked.Contains(winningProvider);
                                                                 });

            using ConfigurationManager filtered = new ConfigurationManager();
            filtered.AddInMemoryCollection(settings);

            Dictionary<String, Object> json = filtered.GetChildren()
                                                      .ToDictionary(section => section.Key, ToJsonValue);

            return Results.Ok(json);
        });
    }

    private static object? ToJsonValue(IConfigurationSection section) {
        IConfigurationSection[] children = section.GetChildren().ToArray();

        if (children.Length == 0) {
            return section.Value;
        }

        bool isArray = children
            .Select((child, index) =>
                child.Key == index.ToString(CultureInfo.InvariantCulture))
            .All(matches => matches);

        if (isArray) {
            return children.Select(ToJsonValue).ToArray();
        }

        return children.ToDictionary(child => child.Key, ToJsonValue);
    }
}
