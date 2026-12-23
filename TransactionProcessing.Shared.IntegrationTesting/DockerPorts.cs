namespace TransactionProcessing.Shared.IntegrationTesting;

using System;

public static class DockerPorts
{
    public static readonly Int32 FileProcessorPort = 5009;

    public static readonly Int32 CallbackHandlerPort = 5010;
    
    public static readonly Int32 KurrentDbHttpPort = 2113;

    //public static readonly Int32 EventStoreTcpDockerPort = 1113;

    public static readonly Int32 MessagingServicePort = 5006;

    public static readonly Int32 SecurityServicePort = 5001;

    public static readonly Int32 TestHostPort = 9000;

    public static readonly Int32 TransactionProcessorAclPort = 5003;

    public static readonly Int32 TransactionProcessorPort = 5002;
    public static readonly Int32 ConfigurationHostPort = 9200;

    public static readonly Int32 EstateManagementUiPort = 5004;
    public static readonly Int32 EstateReportingPort = 5011;

    public static readonly Int32 SubscriptionServicePort = 8080;
    public static readonly Int32 SqlServerPort = 1433;
    public static readonly Int32 ConfigServicePort = 9300;
}
