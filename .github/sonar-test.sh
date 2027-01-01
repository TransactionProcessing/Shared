#!/usr/bin/env bash
set -euo pipefail

if [ "$GITHUB_EVENT_NAME" = "pull_request" ] || [ "$GITHUB_EVENT_NAME" = "push" ]; then
  mkdir -p TestResults/sonar
  for project in \
    "TransactionProcessing.ApiDefaults.Tests/TransactionProcessing.ApiDefaults.Tests.csproj" \
    "TransactionProcessing.CertificateDefaults.Tests/TransactionProcessing.CertificateDefaults.Tests.csproj" \
    "TransactionProcessing.ConfigurationService.Tests/TransactionProcessing.ConfigurationService.Tests.csproj" \
    "TransactionProcessing.Shared.EventStore.Tests/TransactionProcessing.Shared.EventStore.Tests.csproj" \
    "TransactionProcessing.Shared.Tests/TransactionProcessing.Shared.Tests.csproj" \
    "TransactionProcessing.UnionResults.AspNetCore.Tests/TransactionProcessing.UnionResults.AspNetCore.Tests.csproj" \
    "TransactionProcessing.UnionResults.Tests/TransactionProcessing.UnionResults.Tests.csproj"; do
    results="$GITHUB_WORKSPACE/TestResults/sonar/$(basename "$project" .csproj)"
    dotnet test --project "$project" --configuration Release --no-build --no-restore --results-directory "$results" \
      --coverlet --coverlet-output-format opencover --coverlet-exclude "[xunit*]*" \
      --coverlet-exclude-by-attribute Obsolete --coverlet-exclude-by-attribute GeneratedCodeAttribute \
      --coverlet-exclude-by-attribute CompilerGeneratedAttribute --coverlet-exclude-by-attribute ExcludeFromCodeCoverageAttribute
    if ! find "$results" -type f -name '*opencover*.xml' -print -quit | grep -q .; then
      echo "Coverage report missing for $project" >&2
      exit 1
    fi
  done
fi
