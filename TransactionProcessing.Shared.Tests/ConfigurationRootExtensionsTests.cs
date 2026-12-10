namespace TransactionProcessing.Shared.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using Extensions;
using Microsoft.Extensions.Configuration;
using Shouldly;
using Xunit;

/// <summary>
/// 
/// </summary>
public partial class SharedTests
{

    /// <summary>
    /// Configurations the root extensions log configuration configuration is logged.
    /// </summary>
    [Fact]
    public void ConfigurationRootExtensions_LogConfiguration_ConfigurationIsLogged()
    {
        IConfigurationBuilder builder = new ConfigurationBuilder().AddInMemoryCollection(TestHelpers.DefaultAppSettings);

        IConfigurationRoot configuration = builder.Build();

        TestLogger testLogger = new();
        Action<String> loggerAction = testLogger.LogInformation;

        configuration.LogConfiguration(loggerAction);

        String[] loggedEntries = this.FilterLogEntries(testLogger);
        Int32 expectedCount = TestHelpers.DefaultAppSettings.Count; // 5 headers
        loggedEntries.Length.ShouldBe(expectedCount, String.Join(Environment.NewLine, loggedEntries.ToArray()));
    }

    [Fact]
    public void ConfigurationRootExtensions_LogConfiguration_RedactsAllValues()
    {
        const String secret = "sensitive-sentinel-value";
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<String, String> { ["Payments:ApiKey"] = secret })
            .Build();
        TestLogger testLogger = new();

        configuration.LogConfiguration(testLogger.LogInformation);

        String[] entries = testLogger.GetLogEntries().ToArray();
        entries.ShouldNotContain(entry => entry.Contains(secret, StringComparison.Ordinal));
        entries.ShouldContain(entry => entry.Contains("[REDACTED]", StringComparison.Ordinal));
    }

    private string[] FilterLogEntries(TestLogger testLogger)
    {
        return testLogger.GetLogEntries().Where(l => !l.Contains("PSLockDownPolicy") && !String.IsNullOrEmpty(l))
            .Where(l => !l.Contains("Configuration Section"))
            .Where(l => !l.Contains("CF_USER_TEXT_ENCODING"))
            .Where(l => !l.Contains("COMPAT_LAYER")).ToArray();
    }

    /// <summary>
    /// Configurations the root extensions log configuration no configuration no configuration is logged.
    /// </summary>
    [Fact]
    public void ConfigurationRootExtensions_LogConfiguration_NoConfiguration_NoConfigurationIsLogged()
    {
        IConfigurationBuilder builder = new ConfigurationBuilder();

        IConfigurationRoot configuration = builder.Build();

        TestLogger testLogger = new();
        Action<String> loggerAction = testLogger.LogInformation;

        configuration.LogConfiguration(loggerAction);

        String[] loggedEntries = this.FilterLogEntries(testLogger);
        loggedEntries.Length.ShouldBe(0);
    }

    /// <summary>
    /// Configurations the root extensions log configuration null action error is thrown.
    /// </summary>
    [Fact]
    public void ConfigurationRootExtensions_LogConfiguration_NullAction_ErrorIsThrown()
    {
        IConfigurationBuilder builder = new ConfigurationBuilder().AddInMemoryCollection(TestHelpers.DefaultAppSettings).AddEnvironmentVariables();

        IConfigurationRoot configuration = builder.Build();

        Action<String> loggerAction = null;

        Should.Throw<ArgumentNullException>(() => configuration.LogConfiguration(loggerAction));
    }

}
