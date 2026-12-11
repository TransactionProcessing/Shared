namespace TransactionProcessing.Shared.IntegrationTesting;

using System;

public static class DockerPorts
{
    public static readonly Int32 FileProcessorDockerPort = 5009;

    public static readonly Int32 CallbackHandlerDockerPort = 5010;
    
    public static readonly Int32 KurrentDbHttpDockerPort = 2113;

    //public static readonly Int32 EventStoreTcpDockerPort = 1113;

    public static readonly Int32 MessagingServiceDockerPort = 5006;

    public static readonly Int32 SecurityServiceDockerPort = 5001;

    public static readonly Int32 TestHostPort = 9000;

    public static readonly Int32 TransactionProcessorAclDockerPort = 5003;

    public static readonly Int32 TransactionProcessorDockerPort = 5002;
    public static readonly Int32 ConfigHostDockerPort = 9200;

    public static readonly Int32 EstateManagementUIDockerPort = 5004;
    public static readonly Int32 EstateReportingDockerPort = 5011;

    public static readonly Int32 SubscriptionServiceDockerPort = 8080;
    public static readonly Int32 SqlServerDockerPort = 1433;
    public static readonly Int32 ConfigServiceDockerPort = 9300;
}
