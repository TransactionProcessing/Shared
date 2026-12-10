using Microsoft.Extensions.Configuration;

namespace TransactionProcessing.ConfigurationService;

internal sealed class ConfigurationServiceSource(ConfigurationServiceOptions options) : IConfigurationSource
{
    public IConfigurationProvider Build(IConfigurationBuilder builder) => new HostedConfigurationProvider(options);
}
