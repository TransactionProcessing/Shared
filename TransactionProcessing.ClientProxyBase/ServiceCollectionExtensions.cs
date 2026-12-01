using Microsoft.Extensions.DependencyInjection;
using System;

namespace TransactionProcessing.ClientProxyBase;

public static class ServiceCollectionExtensions
{
    public static IHttpClientBuilder RegisterHttpClient<TInterface, TImplementation>(
        this IServiceCollection services, Boolean ignoreCertificateErrors = false)
        where TInterface : class
        where TImplementation : class, TInterface
    {
        services.AddTransient<CorrelationIdHandler>();

        if (ignoreCertificateErrors) {
            services.AddHttpClient<TInterface, TImplementation>()
                    .AddHttpMessageHandler<CorrelationIdHandler>()
                    .ConfigurePrimaryHttpMessageHandler(GetSocketsHttpHandler.GetHandler);
        }
        else {
            services.AddHttpClient<TInterface, TImplementation>()
                    .AddHttpMessageHandler<CorrelationIdHandler>();
        }

        return services.AddHttpClient<TImplementation>();
    }
}