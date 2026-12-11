FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base
WORKDIR /app
EXPOSE 9300


# This stage is used to build the service project
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY ["Directory.Packages.props","."]
COPY ["TransactionProcessing.ConfigurationService.Hosting/TransactionProcessing.ConfigurationService.Hosting.csproj","TransactionProcessing.ConfigurationService.Hosting/"]
COPY ["TransactionProcessing.ApiDefaults/TransactionProcessing.ApiDefaults.csproj","TransactionProcessing.ApiDefaults/"]
COPY ["TransactionProcessing.CertificateDefaults/TransactionProcessing.CertificateDefaults.csproj","TransactionProcessing.CertificateDefaults/"]
COPY ["TransactionProcessing.ConfigurationService/TransactionProcessing.ConfigurationService.csproj","TransactionProcessing.ConfigurationService/"]
RUN dotnet restore "./TransactionProcessing.ConfigurationService.Hosting/TransactionProcessing.ConfigurationService.Hosting.csproj"
COPY . .
WORKDIR "/src/TransactionProcessing.ConfigurationService.Hosting"
RUN dotnet build "./TransactionProcessing.ConfigurationService.Hosting.csproj" -c Release -o /app/build

# This stage is used to publish the service project to be copied to the final stage
FROM build AS publish
RUN dotnet publish "./TransactionProcessing.ConfigurationService.Hosting.csproj" -c Release -o /app/publish /p:UseAppHost=false

# This stage is used in production or when running from VS in regular mode (Default when not using the Debug configuration)
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "TransactionProcessing.ConfigurationService.Hosting.dll"]