using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace TransactionProcessing.ConfigurationService.Hosting;

public sealed class ConfigurationOperations(ConfigurationServiceDbContext database)
{
    private const string InstanceScope = "instance";
    private static readonly JsonDocumentOptions JsonOptions = new() { MaxDepth = 64, CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public async Task<ServiceRegistration> AddServiceAsync(string serviceId, string displayName, string actor, CancellationToken cancellationToken)
    {
        RequireText(serviceId, nameof(serviceId), 120);
        RequireText(displayName, nameof(displayName), 200);
        if (await database.Services.AnyAsync(service => service.ServiceId == serviceId, cancellationToken))
        {
            throw new ConfigurationOperationException("A service with this ID already exists.", StatusCodes.Status409Conflict);
        }

        await using IDbContextTransaction? transaction = database.Database.IsRelational()
            ? await database.Database.BeginTransactionAsync(cancellationToken)
            : null;
        ServiceRegistration service = new() { ServiceId = serviceId, DisplayName = displayName };
        database.Services.Add(service);
        await database.SaveChangesAsync(cancellationToken);

        List<ConfigurationLayer> sharedLayers = await database.Layers
            .Where(layer => layer.Scope == LayerScope.Shared && layer.Enabled)
            .OrderBy(layer => layer.SortOrder)
            .ThenBy(layer => layer.Name)
            .ToListAsync(cancellationToken);
        database.LayerAssignments.AddRange(sharedLayers.Select(layer => new LayerAssignment
        {
            ServiceId = serviceId,
            EnvironmentName = InstanceScope,
            LayerId = layer.Id
        }));
        await database.SaveChangesAsync(cancellationToken);
        await EnsureServiceLayersAsync(serviceId, actor, cancellationToken);
        Audit(actor, "service.created", serviceId, null);
        await database.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return service;
    }

    public async Task<bool> SetServiceEnabledAsync(string serviceId, bool enabled, string actor, CancellationToken cancellationToken)
    {
        ServiceRegistration? service = await database.Services.SingleOrDefaultAsync(item => item.ServiceId == serviceId, cancellationToken);
        if (service is null)
        {
            return false;
        }

        if (service.Enabled != enabled)
        {
            service.Enabled = enabled;
            if (enabled)
            {
                await AssignMissingSharedLayersAsync(service, cancellationToken);
            }
            Audit(actor, enabled ? "service.restored" : "service.removed", serviceId, enabled ? "Service re-enabled." : "Logical delete; configuration and history retained.");
            await database.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    public async Task<ServiceConfigurationDraft?> GetServiceConfigurationAsync(string serviceId, CancellationToken cancellationToken)
    {
        ServiceRegistration? service = await database.Services.SingleOrDefaultAsync(item => item.ServiceId == serviceId && item.Enabled, cancellationToken);
        if (service is null)
        {
            return null;
        }

        await EnsureServiceLayersAsync(serviceId, "system", cancellationToken);

        List<LayerAssignment> assignments = await database.LayerAssignments
            .Include(item => item.Layer)
            .Where(item => item.ServiceId == serviceId && item.EnvironmentName == InstanceScope && item.Enabled && item.Layer!.Enabled)
            .ToListAsync(cancellationToken);
        assignments = OrderAssignments(assignments);
        PublishedConfiguration? published = await database.PublishedConfigurations.SingleOrDefaultAsync(
            item => item.ServiceId == serviceId && item.EnvironmentName == InstanceScope,
            cancellationToken);
        string jsonDocument = assignments.Count == 0
            ? "{}"
            : ConfigurationJsonMerger.Merge(assignments.Select(item => item.Layer!.JsonDocument));

        return new ServiceConfigurationDraft(
            serviceId,
            jsonDocument,
            published?.Revision,
            published?.PublishedAt,
            assignments.Select((item, order) => new ServiceLayerSummary(item.LayerId, item.Layer!.Name, item.Layer.Scope.ToString(), order)).ToArray());
    }

    private async Task EnsureServiceLayersAsync(string serviceId, string actor, CancellationToken cancellationToken)
    {
        await using IDbContextTransaction? transaction = database.Database.IsRelational() && database.Database.CurrentTransaction is null
            ? await database.Database.BeginTransactionAsync(cancellationToken)
            : null;
        List<LayerAssignment> assignments = await database.LayerAssignments
            .Include(item => item.Layer)
            .Where(item => item.ServiceId == serviceId && item.EnvironmentName == InstanceScope)
            .ToListAsync(cancellationToken);
        List<ConfigurationLayer> serviceLayers = assignments
            .Where(item => item.Layer?.Scope == LayerScope.Service)
            .Select(item => item.Layer!)
            .DistinctBy(layer => layer.Id)
            .OrderBy(layer => layer.SortOrder)
            .ToList();
        ConfigurationLayer? baseLayer = serviceLayers.SingleOrDefault(layer => string.Equals(layer.Name, "Base", StringComparison.OrdinalIgnoreCase));
        ConfigurationLayer? environmentLayer = serviceLayers.SingleOrDefault(layer => string.Equals(layer.Name, "Environment", StringComparison.OrdinalIgnoreCase));
        List<ConfigurationLayer> legacyLayers = serviceLayers
            .Where(layer => layer != baseLayer && layer != environmentLayer)
            .ToList();
        if (baseLayer is not null && environmentLayer is not null && legacyLayers.Count == 0)
        {
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return;
        }

        if (baseLayer is null)
        {
            string baseJson = ConfigurationJsonMerger.Merge(legacyLayers
                .Where(layer => layer.Enabled)
                .Select(layer => layer.JsonDocument));
            baseLayer = new ConfigurationLayer
            {
                Name = "Base",
                Scope = LayerScope.Service,
                ServiceId = serviceId,
                EnvironmentName = InstanceScope,
                JsonDocument = baseJson,
                SortOrder = 0
            };
            database.Layers.Add(baseLayer);
        }
        else if (legacyLayers.Any(layer => layer.Enabled))
        {
            baseLayer.JsonDocument = ConfigurationJsonMerger.Merge(
                [baseLayer.JsonDocument, .. legacyLayers.Where(layer => layer.Enabled).Select(layer => layer.JsonDocument)]);
        }

        if (environmentLayer is null)
        {
            environmentLayer = new ConfigurationLayer
            {
                Name = "Environment",
                Scope = LayerScope.Service,
                ServiceId = serviceId,
                EnvironmentName = InstanceScope,
                JsonDocument = "{}",
                SortOrder = 1
            };
            database.Layers.Add(environmentLayer);
        }

        baseLayer.SortOrder = 0;
        environmentLayer.SortOrder = 1;

        foreach (ConfigurationLayer legacyLayer in legacyLayers)
        {
            legacyLayer.Enabled = false;
        }

        List<LayerAssignment> retainedAssignments = assignments
            .Where(item => item.Layer?.Scope != LayerScope.Service)
            .ToList();
        database.LayerAssignments.RemoveRange(assignments);
        await database.SaveChangesAsync(cancellationToken);

        List<LayerAssignment> orderedAssignments = retainedAssignments.ToList();
        orderedAssignments.Add(new LayerAssignment
        {
            ServiceId = serviceId,
            EnvironmentName = InstanceScope,
            LayerId = baseLayer.Id
        });
        orderedAssignments.Add(new LayerAssignment
        {
            ServiceId = serviceId,
            EnvironmentName = InstanceScope,
            LayerId = environmentLayer.Id
        });
        database.LayerAssignments.AddRange(orderedAssignments);
        Audit(actor, "service.layers.initialized", serviceId, "Initialized base and environment configuration layers.");
        await database.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public async Task<ConfigurationLayer> AddLayerAsync(LayerInput input, string actor, CancellationToken cancellationToken)
    {
        ValidateLayerInput(input);
        await using IDbContextTransaction? transaction = input.Scope == LayerScope.Shared && database.Database.IsRelational()
            ? await database.Database.BeginTransactionAsync(cancellationToken)
            : null;
        if (await database.Layers.AnyAsync(layer => layer.Scope == input.Scope
                && layer.Name == input.Name
                && layer.ServiceId == input.ServiceId
                && layer.EnvironmentName == input.EnvironmentName, cancellationToken))
        {
            throw new ConfigurationOperationException("A layer with this name already exists in that scope.", StatusCodes.Status409Conflict);
        }

        ConfigurationLayer layer = new()
        {
            Name = input.Name,
            Scope = input.Scope,
            ServiceId = input.Scope == LayerScope.Service ? input.ServiceId : null,
            EnvironmentName = input.Scope is LayerScope.Instance or LayerScope.Service ? input.EnvironmentName : null,
            JsonDocument = NormalizeJson(input.JsonDocument),
            SortOrder = await NextLayerSortOrderAsync(input, cancellationToken)
        };
        database.Layers.Add(layer);
        Audit(actor, "layer.created", layer.Name, input.ChangeNote);
        await database.SaveChangesAsync(cancellationToken);

        if (layer.Scope == LayerScope.Shared)
        {
            List<ServiceRegistration> services = await database.Services.ToListAsync(cancellationToken);
            foreach (ServiceRegistration service in services)
            {
                database.LayerAssignments.Add(new LayerAssignment
                {
                    ServiceId = service.ServiceId,
                    EnvironmentName = InstanceScope,
                    LayerId = layer.Id
                });
            }

            await database.SaveChangesAsync(cancellationToken);
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return layer;
    }

    private async Task AssignMissingSharedLayersAsync(ServiceRegistration service, CancellationToken cancellationToken)
    {
        List<Guid> assignedLayerIds = await database.LayerAssignments
            .Where(assignment => assignment.ServiceId == service.ServiceId && assignment.EnvironmentName == InstanceScope)
            .Select(assignment => assignment.LayerId)
            .ToListAsync(cancellationToken);
        List<ConfigurationLayer> missingSharedLayers = await database.Layers
            .Where(layer => layer.Scope == LayerScope.Shared && layer.Enabled && !assignedLayerIds.Contains(layer.Id))
            .ToListAsync(cancellationToken);

        database.LayerAssignments.AddRange(missingSharedLayers.Select(layer => new LayerAssignment
        {
            ServiceId = service.ServiceId,
            EnvironmentName = InstanceScope,
            LayerId = layer.Id
        }));
    }

    private async Task<int> NextLayerSortOrderAsync(LayerInput input, CancellationToken cancellationToken)
    {
        IQueryable<ConfigurationLayer> layers = database.Layers.Where(layer => layer.Scope == input.Scope);
        if (input.Scope == LayerScope.Service)
        {
            layers = layers.Where(layer => layer.ServiceId == input.ServiceId && layer.EnvironmentName == input.EnvironmentName);
        }
        else if (input.Scope == LayerScope.Instance)
        {
            layers = layers.Where(layer => layer.EnvironmentName == input.EnvironmentName);
        }

        return (await layers.Select(layer => (int?)layer.SortOrder).MaxAsync(cancellationToken) ?? -1) + 1;
    }

    public async Task<ConfigurationLayer?> UpdateLayerAsync(Guid id, LayerUpdateInput input, string actor, CancellationToken cancellationToken)
    {
        ConfigurationLayer? layer = await database.Layers.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (layer is null)
        {
            return null;
        }

        layer.Name = string.IsNullOrWhiteSpace(input.Name) ? layer.Name : RequiredText(input.Name, nameof(input.Name), 160);
        layer.JsonDocument = NormalizeJson(input.JsonDocument);
        layer.Enabled = input.Enabled;
        layer.UpdatedAt = DateTimeOffset.UtcNow;
        Audit(actor, "layer.updated", layer.Name, input.ChangeNote);
        await database.SaveChangesAsync(cancellationToken);
        return layer;
    }

    public async Task<bool> ReplaceAssignmentsAsync(string serviceId, string environmentName, IReadOnlyList<LayerAssignmentInput> assignments, string actor, string? changeNote, CancellationToken cancellationToken)
    {
        ValidateName(serviceId, nameof(serviceId), 120);
        ValidateName(environmentName, nameof(environmentName), 80);
        if (!await database.Services.AnyAsync(service => service.ServiceId == serviceId && service.Enabled, cancellationToken))
        {
            return false;
        }

        if (assignments.Select(item => item.LayerId).Distinct().Count() != assignments.Count)
        {
            throw new ConfigurationOperationException("Layer IDs must be unique.", StatusCodes.Status400BadRequest);
        }

        Guid[] layerIds = assignments.Select(item => item.LayerId).ToArray();
        List<ConfigurationLayer> layers = await database.Layers.Where(layer => layerIds.Contains(layer.Id)).ToListAsync(cancellationToken);
        if (layers.Count != layerIds.Length || layers.Any(layer => !CanAssign(layer, serviceId, environmentName)))
        {
            throw new ConfigurationOperationException("One or more layers do not exist or do not match this service and environment.", StatusCodes.Status400BadRequest);
        }

        List<LayerAssignment> current = await database.LayerAssignments
            .Where(assignment => assignment.ServiceId == serviceId && assignment.EnvironmentName == environmentName)
            .ToListAsync(cancellationToken);
        database.LayerAssignments.RemoveRange(current);
        database.LayerAssignments.AddRange(assignments.Select(item => new LayerAssignment
        {
            ServiceId = serviceId,
            EnvironmentName = environmentName,
            LayerId = item.LayerId,
            Enabled = item.Enabled
        }));
        Audit(actor, "layers.ordered", $"{serviceId}/{environmentName}", changeNote);
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> ReorderSharedLayersAsync(IReadOnlyList<Guid> layerIds, string actor, CancellationToken cancellationToken)
    {
        List<ConfigurationLayer> layers = await database.Layers.Where(layer => layer.Scope == LayerScope.Shared).ToListAsync(cancellationToken);
        if (layerIds.Count != layers.Count || layerIds.Distinct().Count() != layerIds.Count || layers.Any(layer => !layerIds.Contains(layer.Id)))
        {
            throw new ConfigurationOperationException("The order must include every shared layer exactly once.", StatusCodes.Status400BadRequest);
        }

        await using IDbContextTransaction? transaction = database.Database.IsRelational()
            ? await database.Database.BeginTransactionAsync(cancellationToken)
            : null;
        for (int index = 0; index < layerIds.Count; index++)
        {
            layers.Single(layer => layer.Id == layerIds[index]).SortOrder = index;
        }

        Audit(actor, "shared-layers.ordered", "instance", "Shared precedence reordered for every service.");
        await database.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> ReorderServiceLayersAsync(string serviceId, IReadOnlyList<Guid> layerIds, string actor, CancellationToken cancellationToken)
    {
        if (!await database.Services.AnyAsync(service => service.ServiceId == serviceId && service.Enabled, cancellationToken)) return false;
        await using IDbContextTransaction? transaction = database.Database.IsRelational()
            ? await database.Database.BeginTransactionAsync(cancellationToken)
            : null;
        List<ConfigurationLayer> serviceLayers = await database.LayerAssignments
            .Include(assignment => assignment.Layer)
            .Where(assignment => assignment.ServiceId == serviceId && assignment.EnvironmentName == InstanceScope)
            .Where(assignment => assignment.Layer!.Scope == LayerScope.Service)
            .Select(assignment => assignment.Layer!)
            .ToListAsync(cancellationToken);
        if (layerIds.Count != serviceLayers.Count || layerIds.Distinct().Count() != layerIds.Count
            || serviceLayers.Any(layer => !layerIds.Contains(layer.Id)))
        {
            throw new ConfigurationOperationException("The order must include every service layer exactly once.", StatusCodes.Status400BadRequest);
        }

        for (int index = 0; index < layerIds.Count; index++)
        {
            serviceLayers.Single(layer => layer.Id == layerIds[index]).SortOrder = index;
        }
        Audit(actor, "service-layers.ordered", serviceId, "Service layer precedence reordered.");
        await database.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static List<LayerAssignment> OrderAssignments(IEnumerable<LayerAssignment> assignments) => assignments
        .OrderBy(assignment => assignment.Layer?.Scope switch
        {
            LayerScope.Shared => 0,
            LayerScope.Instance => 1,
            LayerScope.Service => 2,
            _ => 3
        })
        .ThenBy(assignment => assignment.Layer?.SortOrder ?? 0)
        .ThenBy(assignment => assignment.Layer?.Name, StringComparer.Ordinal)
        .ToList();

    public async Task<IReadOnlyList<PublishedConfiguration>> PublishEnvironmentAsync(string environmentName, string actor, string? changeNote, CancellationToken cancellationToken)
    {
        ValidateName(environmentName, nameof(environmentName), 80);
        await using IDbContextTransaction? transaction = database.Database.IsRelational()
            ? await database.Database.BeginTransactionAsync(cancellationToken)
            : null;

        List<PublishedConfiguration> results = await PublishEnvironmentCoreAsync(environmentName, actor, changeNote, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return results;
    }

    public async Task<PublishedConfiguration?> RestoreAsync(string serviceId, string environmentName, int revisionNumber, string actor, string? changeNote, CancellationToken cancellationToken)
    {
        ConfigurationRevision? revision = await database.Revisions.SingleOrDefaultAsync(
            item => item.ServiceId == serviceId && item.EnvironmentName == environmentName && item.Revision == revisionNumber,
            cancellationToken);
        if (revision is null)
        {
            return null;
        }

        PublishedConfiguration? current = await database.PublishedConfigurations.SingleOrDefaultAsync(
            item => item.ServiceId == serviceId && item.EnvironmentName == environmentName,
            cancellationToken);
        int nextRevision = (current?.Revision ?? 0) + 1;
        PublishedConfiguration restored = new()
        {
            ServiceId = serviceId,
            EnvironmentName = environmentName,
            Revision = nextRevision,
            ETag = NewETag(nextRevision),
            JsonDocument = revision.JsonDocument,
            PublishedAt = DateTimeOffset.UtcNow
        };

        if (current is null)
        {
            database.PublishedConfigurations.Add(restored);
        }
        else
        {
            current.Revision = restored.Revision;
            current.ETag = restored.ETag;
            current.JsonDocument = restored.JsonDocument;
            current.PublishedAt = restored.PublishedAt;
        }

        database.Revisions.Add(NewRevision(restored, actor, changeNote));
        Audit(actor, "configuration.restored", $"{serviceId}/{environmentName}/{revisionNumber}", changeNote);
        await database.SaveChangesAsync(cancellationToken);
        return restored;
    }

    public async Task<SeedImportResult> ImportSeedAsync(SeedBundle bundle, string actor, CancellationToken cancellationToken)
    {
        ValidateSeed(bundle);
        if (await database.SeedImports.AnyAsync(seed => seed.SeedId == bundle.SeedId, cancellationToken))
        {
            return new SeedImportResult(true, Array.Empty<SeededApiKey>());
        }

        await using IDbContextTransaction? transaction = database.Database.IsRelational()
            ? await database.Database.BeginTransactionAsync(cancellationToken)
            : null;

        List<SeededApiKey> createdKeys = [];
        foreach (SeedService serviceSeed in bundle.Services)
        {
            ServiceRegistration? service = await database.Services.SingleOrDefaultAsync(item => item.ServiceId == serviceSeed.ServiceId, cancellationToken);
            if (service is null)
            {
                service = new ServiceRegistration { ServiceId = serviceSeed.ServiceId, DisplayName = serviceSeed.DisplayName };
                database.Services.Add(service);
            }

            if (await database.LayerAssignments.AnyAsync(item => item.ServiceId == serviceSeed.ServiceId && item.EnvironmentName == InstanceScope, cancellationToken)
                || await database.PublishedConfigurations.AnyAsync(item => item.ServiceId == serviceSeed.ServiceId && item.EnvironmentName == InstanceScope, cancellationToken))
            {
                throw new ConfigurationOperationException($"Service '{serviceSeed.ServiceId}' already has configuration in this instance '{InstanceScope}'.", StatusCodes.Status409Conflict);
            }

            List<LayerAssignment> serviceAssignments = [];
            foreach (SeedLayer layerSeed in serviceSeed.Layers.OrderBy(item => item.Order))
            {
                LayerInput layerInput = new(layerSeed.Name, layerSeed.Scope, serviceSeed.ServiceId, InstanceScope, layerSeed.JsonDocument, null);
                ValidateLayerInput(layerInput);
                string? layerService = layerSeed.Scope == LayerScope.Service ? serviceSeed.ServiceId : null;
                string? layerEnvironment = layerSeed.Scope is LayerScope.Instance or LayerScope.Service ? InstanceScope : null;
                ConfigurationLayer? layer = database.Layers.Local.FirstOrDefault(candidate => candidate.Scope == layerSeed.Scope
                    && candidate.Name == layerSeed.Name && candidate.ServiceId == layerService && candidate.EnvironmentName == layerEnvironment)
                    ?? await database.Layers.SingleOrDefaultAsync(candidate => candidate.Scope == layerSeed.Scope
                        && candidate.Name == layerSeed.Name && candidate.ServiceId == layerService && candidate.EnvironmentName == layerEnvironment, cancellationToken);
                if (layer is null)
                {
                    layer = new ConfigurationLayer
                    {
                        Name = layerSeed.Name,
                        Scope = layerSeed.Scope,
                        ServiceId = layerService,
                        EnvironmentName = layerEnvironment,
                        JsonDocument = NormalizeJson(layerSeed.JsonDocument),
                        SortOrder = layerSeed.Order
                    };
                    database.Layers.Add(layer);
                }

                serviceAssignments.Add(new LayerAssignment
                {
                    ServiceId = serviceSeed.ServiceId,
                    EnvironmentName = InstanceScope,
                    LayerId = layer.Id
                });
            }

            database.LayerAssignments.AddRange(serviceAssignments);
            string apiKey = string.IsNullOrWhiteSpace(serviceSeed.ApiKey) ? ApiKeyHasher.Generate() : serviceSeed.ApiKey;
            database.ApiKeys.Add(new RuntimeApiKey
            {
                ServiceId = serviceSeed.ServiceId,
                EnvironmentName = InstanceScope,
                Name = "bootstrap",
                Hash = ApiKeyHasher.Hash(apiKey)
            });
            createdKeys.Add(new SeededApiKey(serviceSeed.ServiceId, apiKey));
        }

        database.SeedImports.Add(new SeedImport { SeedId = bundle.SeedId, Actor = actor });
        Audit(actor, "seed.imported", bundle.SeedId, bundle.ChangeNote);
        await database.SaveChangesAsync(cancellationToken);

        foreach (SeedService serviceSeed in bundle.Services)
        {
            await EnsureServiceLayersAsync(serviceSeed.ServiceId, actor, cancellationToken);
        }

        await PublishEnvironmentCoreAsync(InstanceScope, actor, $"Initial seed: {bundle.SeedId}", cancellationToken);

        await database.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return new SeedImportResult(false, createdKeys);
    }

    private async Task<List<PublishedConfiguration>> PublishEnvironmentCoreAsync(string environmentName, string actor, string? changeNote, CancellationToken cancellationToken)
    {
        List<ServiceRegistration> services = await database.Services.Where(service => service.Enabled).OrderBy(service => service.ServiceId).ToListAsync(cancellationToken);
        List<PublishedConfiguration> results = [];
        foreach (ServiceRegistration service in services)
        {
            List<LayerAssignment> assignments = await database.LayerAssignments
                .Include(assignment => assignment.Layer)
                .Where(assignment => assignment.ServiceId == service.ServiceId && assignment.EnvironmentName == environmentName && assignment.Enabled && assignment.Layer!.Enabled)
                .ToListAsync(cancellationToken);
            assignments = OrderAssignments(assignments);
            PublishedConfiguration? current = await database.PublishedConfigurations.SingleOrDefaultAsync(
                item => item.ServiceId == service.ServiceId && item.EnvironmentName == environmentName,
                cancellationToken);
            if (assignments.Count == 0 && current is null)
            {
                continue;
            }

            string effectiveJson = assignments.Count == 0
                ? "{}"
                : ConfigurationJsonMerger.Merge(assignments.Select(assignment => assignment.Layer!.JsonDocument));
            int revision = (current?.Revision ?? 0) + 1;
            PublishedConfiguration published = new()
            {
                ServiceId = service.ServiceId,
                EnvironmentName = environmentName,
                Revision = revision,
                ETag = NewETag(revision),
                JsonDocument = effectiveJson,
                PublishedAt = DateTimeOffset.UtcNow
            };

            if (current is null)
            {
                database.PublishedConfigurations.Add(published);
            }
            else
            {
                current.Revision = published.Revision;
                current.ETag = published.ETag;
                current.JsonDocument = published.JsonDocument;
                current.PublishedAt = published.PublishedAt;
            }

            database.Revisions.Add(NewRevision(published, actor, changeNote));
            Audit(actor, "configuration.published", $"{service.ServiceId}/{environmentName}", changeNote);
            results.Add(published);
        }

        return results;
    }

    private static ConfigurationRevision NewRevision(PublishedConfiguration configuration, string actor, string? changeNote) => new()
    {
        ServiceId = configuration.ServiceId,
        EnvironmentName = configuration.EnvironmentName,
        Revision = configuration.Revision,
        JsonDocument = configuration.JsonDocument,
        Actor = actor,
        ChangeNote = changeNote,
        PublishedAt = configuration.PublishedAt
    };

    private void Audit(string actor, string action, string target, string? note) => database.AuditEntries.Add(new ConfigurationAuditEntry
    {
        Actor = actor,
        Action = action,
        Target = target,
        ChangeNote = note
    });

    private static void ValidateSeed(SeedBundle bundle)
    {
        RequireText(bundle.SeedId, nameof(bundle.SeedId), 120);
        if (bundle.Services is null || bundle.Services.Count == 0)
        {
            throw new ConfigurationOperationException("A seed bundle must contain at least one service.", StatusCodes.Status400BadRequest);
        }

        if (bundle.Services.Select(service => service.ServiceId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != bundle.Services.Count)
        {
            throw new ConfigurationOperationException("A seed bundle cannot repeat a service within one configuration-service instance.", StatusCodes.Status400BadRequest);
        }

        foreach (SeedService service in bundle.Services)
        {
            RequireText(service.ServiceId, nameof(service.ServiceId), 120);
            RequireText(service.DisplayName, nameof(service.DisplayName), 200);
            if (service.Layers is null || service.Layers.Count == 0)
            {
                throw new ConfigurationOperationException($"Service '{service.ServiceId}' must include at least one layer.", StatusCodes.Status400BadRequest);
            }

            if (service.Layers.Select(layer => (layer.Name, layer.Scope)).Distinct().Count() != service.Layers.Count
                || service.Layers.Select(layer => layer.Order).Distinct().Count() != service.Layers.Count)
            {
                throw new ConfigurationOperationException($"Service '{service.ServiceId}' has duplicate layer names or order values.", StatusCodes.Status400BadRequest);
            }
        }
    }

    private static void ValidateLayerInput(LayerInput input)
    {
        RequireText(input.Name, nameof(input.Name), 160);
        if (!Enum.IsDefined(input.Scope))
        {
            throw new ConfigurationOperationException("Layer scope is invalid.", StatusCodes.Status400BadRequest);
        }

        _ = NormalizeJson(input.JsonDocument);
        if (input.Scope == LayerScope.Instance && string.IsNullOrWhiteSpace(input.EnvironmentName))
        {
            throw new ConfigurationOperationException("Instance layers require an instance scope.", StatusCodes.Status400BadRequest);
        }

        if (input.Scope == LayerScope.Service && (string.IsNullOrWhiteSpace(input.ServiceId) || string.IsNullOrWhiteSpace(input.EnvironmentName)))
        {
            throw new ConfigurationOperationException("Service layers require a service ID and environment name.", StatusCodes.Status400BadRequest);
        }
    }

    private static bool CanAssign(ConfigurationLayer layer, string serviceId, string environmentName) => layer.Scope switch
    {
        LayerScope.Shared => true,
        LayerScope.Instance => string.Equals(layer.EnvironmentName, environmentName, StringComparison.OrdinalIgnoreCase),
        LayerScope.Service => string.Equals(layer.ServiceId, serviceId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(layer.EnvironmentName, environmentName, StringComparison.OrdinalIgnoreCase),
        _ => false
    };

    private static string NormalizeJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > 1_048_576)
        {
            throw new ConfigurationOperationException("Configuration JSON is required and must not exceed 1 MiB.", StatusCodes.Status400BadRequest);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json, JsonOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ConfigurationOperationException("Configuration content must be a JSON object.", StatusCodes.Status400BadRequest);
            }

            return JsonSerializer.Serialize(document.RootElement);
        }
        catch (JsonException exception)
        {
            throw new ConfigurationOperationException("Configuration content is not valid JSON.", StatusCodes.Status400BadRequest, exception);
        }
    }

    private static string NewETag(int revision) => $"\"{revision}-{Guid.NewGuid():N}\"";

    private static void RequireText(string? value, string parameterName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength)
        {
            throw new ConfigurationOperationException($"{parameterName} is required and must be at most {maxLength} characters.", StatusCodes.Status400BadRequest);
        }
    }

    private static string RequiredText(string value, string parameterName, int maxLength)
    {
        RequireText(value, parameterName, maxLength);
        return value;
    }

    private static void ValidateName(string? value, string parameterName, int maxLength) => RequireText(value, parameterName, maxLength);
}

public sealed record LayerInput(string Name, LayerScope Scope, string? ServiceId, string? EnvironmentName, string JsonDocument, string? ChangeNote);
public sealed record LayerUpdateInput(string? Name, string JsonDocument, bool Enabled, string? ChangeNote);
public sealed record LayerAssignmentInput(Guid LayerId, bool Enabled = true);
public sealed record ServiceLayerSummary(Guid Id, string Name, string Scope, int Order);
public sealed record ServiceConfigurationDraft(string ServiceId, string JsonDocument, int? PublishedRevision, DateTimeOffset? PublishedAt, IReadOnlyList<ServiceLayerSummary> Layers);
public sealed record SeedLayer(string Name, LayerScope Scope, string JsonDocument, int Order);
public sealed record SeedService(string ServiceId, string DisplayName, IReadOnlyList<SeedLayer> Layers, string? ApiKey = null);
public sealed record SeedBundle(string SeedId, IReadOnlyList<SeedService> Services, string? ChangeNote = null);
public sealed record SeededApiKey(string ServiceId, string ApiKey);
public sealed record SeedImportResult(bool AlreadyImported, IReadOnlyList<SeededApiKey> CreatedApiKeys);

public sealed class ConfigurationOperationException(string message, int statusCode, Exception? innerException = null) : Exception(message, innerException)
{
    public int StatusCode { get; } = statusCode;
}

public static class OperatorPasswordHasher
{
    private const int Iterations = 600_000;

    public static (string Salt, string Hash) Create(string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return (Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    public static bool Verify(string password, string salt, string expectedHash)
    {
        try
        {
            byte[] saltBytes = Convert.FromBase64String(salt);
            byte[] expected = Convert.FromBase64String(expectedHash);
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, saltBytes, Iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
