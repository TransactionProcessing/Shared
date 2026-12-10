using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace TransactionProcessing.ConfigurationService.Hosting;

public static class ConfigurationApiEndpoints
{
    private const string InstanceScope = "instance";

    public static WebApplication MapConfigurationApi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var api = app.NewVersionedApi("Hosted Configuration");
        var v1 = api.MapGroup("/api/v{version:apiVersion}").HasApiVersion(TransactionProcessing.ApiDefaults.ApiVersions.V1);

        v1.MapGet("/configuration/{serviceId}", ReadConfigurationAsync);

        var admin = v1.MapGroup("/admin");
        admin.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting("operator-login");
        admin.MapPost("/logout", (Delegate)LogoutAsync).RequireAuthorization();
        admin.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new { user = user.Identity?.Name })).RequireAuthorization();
        admin.MapGet("/services", ListServicesAsync).RequireAuthorization();
        admin.MapGet("/audit", ListAuditAsync).RequireAuthorization();
        admin.MapPost("/services", CreateServiceAsync).RequireAuthorization();
        admin.MapDelete("/services/{serviceId}", (string serviceId, ClaimsPrincipal user, ConfigurationOperations operations, CancellationToken token) =>
            SetServiceEnabledAsync(serviceId, false, user, operations, token)).RequireAuthorization();
        admin.MapPost("/services/{serviceId}/restore", (string serviceId, ClaimsPrincipal user, ConfigurationOperations operations, CancellationToken token) =>
            SetServiceEnabledAsync(serviceId, true, user, operations, token)).RequireAuthorization();
        admin.MapGet("/services/{serviceId}/configuration", GetServiceConfigurationAsync).RequireAuthorization();
        admin.MapGet("/layers", ListLayersAsync).RequireAuthorization();
        admin.MapPost("/layers", CreateLayerAsync).RequireAuthorization();
        admin.MapPut("/layers/{layerId:guid}", UpdateLayerAsync).RequireAuthorization();
        admin.MapPut("/services/{serviceId}/layers", ReplaceLayersAsync).RequireAuthorization();
        admin.MapPut("/shared-layers/order", ReorderSharedLayersAsync).RequireAuthorization();
        admin.MapPut("/services/{serviceId}/layers/order", ReorderServiceLayersAsync).RequireAuthorization();
        admin.MapPost("/publish", PublishAsync).RequireAuthorization();
        admin.MapGet("/services/{serviceId}/revisions", ListRevisionsAsync).RequireAuthorization();
        admin.MapGet("/services/{serviceId}/revisions/{revision:int}/configuration", GetRevisionConfigurationAsync).RequireAuthorization();
        admin.MapPost("/services/{serviceId}/revisions/{revision:int}/restore", RestoreAsync).RequireAuthorization();
        admin.MapPost("/services/{serviceId}/api-keys", CreateApiKeyAsync).RequireAuthorization();
        admin.MapGet("/services/{serviceId}/api-keys", ListApiKeysAsync).RequireAuthorization();
        admin.MapDelete("/api-keys/{keyId:guid}", RevokeApiKeyAsync).RequireAuthorization();
        admin.MapPost("/operators", CreateOperatorAsync).RequireAuthorization();
        admin.MapPost("/seed", ImportSeedAsync).RequireAuthorization();

        return app;
    }

    private static async Task<IResult> ReadConfigurationAsync(
        string serviceId,
        HttpContext context,
        ConfigurationServiceDbContext database,
        CancellationToken cancellationToken)
    {
        string apiKey = context.Request.Headers["X-Configuration-Key"].ToString();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return Results.Unauthorized();
        }

        string[] hashes = await database.ApiKeys
            .Where(key => key.ServiceId == serviceId && key.EnvironmentName == InstanceScope && key.RevokedAt == null)
            .Select(key => key.Hash)
            .ToArrayAsync(cancellationToken);
        bool authorized = hashes.Any(hash => ApiKeyHasher.Verify(apiKey, hash));
        if (!authorized)
        {
            return Results.Unauthorized();
        }

        if (!await database.Services.AnyAsync(service => service.ServiceId == serviceId && service.Enabled, cancellationToken))
        {
            return Results.NotFound();
        }

        PublishedConfiguration? configuration = await database.PublishedConfigurations.SingleOrDefaultAsync(
            item => item.ServiceId == serviceId && item.EnvironmentName == InstanceScope,
            cancellationToken);
        if (configuration is null)
        {
            return Results.NotFound();
        }

        if (context.Request.Headers.IfNoneMatch.Any(value => string.Equals(value, configuration.ETag, StringComparison.Ordinal)))
        {
            context.Response.Headers.ETag = configuration.ETag;
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        context.Response.Headers.ETag = configuration.ETag;
        return Results.Text(configuration.JsonDocument, "application/json");
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        HttpContext context,
        ConfigurationServiceDbContext database,
        CancellationToken cancellationToken)
    {
        OperatorAccount? account = await database.OperatorAccounts.SingleOrDefaultAsync(item => item.Username == request.Username, cancellationToken);
        if (account is null || !OperatorPasswordHasher.Verify(request.Password, account.PasswordSalt, account.PasswordHash))
        {
            return Results.Unauthorized();
        }

        ClaimsPrincipal principal = new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, account.Username),
            new Claim(ClaimTypes.Name, account.Username),
            new Claim(ClaimTypes.Role, "Administrator")
        ],
        CookieAuthenticationDefaults.AuthenticationScheme));
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        return Results.Ok(new { user = account.Username });
    }

    private static async Task<IResult> LogoutAsync(HttpContext context)
    {
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.NoContent();
    }

    private static async Task<IResult> ListServicesAsync(ConfigurationServiceDbContext database, CancellationToken cancellationToken) =>
        Results.Ok(await database.Services.OrderBy(service => service.ServiceId).ToListAsync(cancellationToken));

    private static async Task<IResult> ListAuditAsync(ConfigurationServiceDbContext database, CancellationToken cancellationToken) =>
        Results.Ok(await database.AuditEntries.OrderByDescending(entry => entry.CreatedAt).Take(200)
            .Select(entry => new { entry.Actor, entry.Action, entry.Target, entry.ChangeNote, entry.CreatedAt })
            .ToListAsync(cancellationToken));

    private static async Task<IResult> CreateServiceAsync(
        ServiceRequest request,
        ClaimsPrincipal user,
        ConfigurationOperations operations,
        CancellationToken cancellationToken)
    {
        try
        {
            ServiceRegistration service = await operations.AddServiceAsync(request.ServiceId, request.DisplayName, Actor(user), cancellationToken);
            return Results.Created($"/api/v1/admin/services/{Uri.EscapeDataString(service.ServiceId)}", service);
        }
        catch (ConfigurationOperationException exception)
        {
            return Results.Problem(exception.Message, statusCode: exception.StatusCode);
        }
    }

    private static async Task<IResult> SetServiceEnabledAsync(
        string serviceId,
        bool enabled,
        ClaimsPrincipal user,
        ConfigurationOperations operations,
        CancellationToken cancellationToken)
    {
        bool updated = await operations.SetServiceEnabledAsync(serviceId, enabled, Actor(user), cancellationToken);
        return updated ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> GetServiceConfigurationAsync(
        string serviceId,
        ConfigurationOperations operations,
        CancellationToken cancellationToken)
    {
        ServiceConfigurationDraft? result = await operations.GetServiceConfigurationAsync(serviceId, cancellationToken);
        return result is null ? Results.NotFound() : Results.Ok(result);
    }

    private static async Task<IResult> ListLayersAsync(ConfigurationServiceDbContext database, CancellationToken cancellationToken) =>
        Results.Ok(await database.Layers.OrderBy(layer => layer.SortOrder).ThenBy(layer => layer.Scope).ThenBy(layer => layer.Name).ToListAsync(cancellationToken));

    private static async Task<IResult> CreateLayerAsync(
        LayerInput request,
        ClaimsPrincipal user,
        ConfigurationOperations operations,
        CancellationToken cancellationToken)
    {
        try
        {
            ConfigurationLayer layer = await operations.AddLayerAsync(request with { EnvironmentName = request.Scope == LayerScope.Shared ? null : InstanceScope }, Actor(user), cancellationToken);
            return Results.Created($"/api/v1/admin/layers/{layer.Id}", layer);
        }
        catch (ConfigurationOperationException exception)
        {
            return Results.Problem(exception.Message, statusCode: exception.StatusCode);
        }
    }

    private static async Task<IResult> UpdateLayerAsync(
        Guid layerId,
        LayerUpdateInput request,
        ClaimsPrincipal user,
        ConfigurationOperations operations,
        CancellationToken cancellationToken)
    {
        try
        {
            ConfigurationLayer? layer = await operations.UpdateLayerAsync(layerId, request, Actor(user), cancellationToken);
            return layer is null ? Results.NotFound() : Results.Ok(layer);
        }
        catch (ConfigurationOperationException exception)
        {
            return Results.Problem(exception.Message, statusCode: exception.StatusCode);
        }
    }

    private static async Task<IResult> ReplaceLayersAsync(
        string serviceId,
        LayerAssignmentsRequest request,
        ClaimsPrincipal user,
        ConfigurationOperations operations,
        CancellationToken cancellationToken)
    {
        try
        {
            bool updated = await operations.ReplaceAssignmentsAsync(serviceId, InstanceScope, request.Items, Actor(user), request.ChangeNote, cancellationToken);
            return updated ? Results.NoContent() : Results.NotFound();
        }
        catch (ConfigurationOperationException exception)
        {
            return Results.Problem(exception.Message, statusCode: exception.StatusCode);
        }
    }

    private static async Task<IResult> ReorderSharedLayersAsync(
        LayerOrderRequest request,
        ClaimsPrincipal user,
        ConfigurationOperations operations,
        CancellationToken cancellationToken)
    {
        try
        {
            await operations.ReorderSharedLayersAsync(request.LayerIds, Actor(user), cancellationToken);
            return Results.NoContent();
        }
        catch (ConfigurationOperationException exception)
        {
            return Results.Problem(exception.Message, statusCode: exception.StatusCode);
        }
    }

    private static async Task<IResult> ReorderServiceLayersAsync(
        string serviceId,
        LayerOrderRequest request,
        ClaimsPrincipal user,
        ConfigurationOperations operations,
        CancellationToken cancellationToken)
    {
        try
        {
            bool updated = await operations.ReorderServiceLayersAsync(serviceId, request.LayerIds, Actor(user), cancellationToken);
            return updated ? Results.NoContent() : Results.NotFound();
        }
        catch (ConfigurationOperationException exception)
        {
            return Results.Problem(exception.Message, statusCode: exception.StatusCode);
        }
    }

    private static async Task<IResult> PublishAsync(
        PublishRequest request,
        ClaimsPrincipal user,
        ConfigurationOperations operations,
        CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<PublishedConfiguration> published = await operations.PublishEnvironmentAsync(InstanceScope, Actor(user), request.ChangeNote, cancellationToken);
            return Results.Ok(published.Select(item => new { item.ServiceId, item.Revision, item.ETag, item.PublishedAt }));
        }
        catch (ConfigurationOperationException exception)
        {
            return Results.Problem(exception.Message, statusCode: exception.StatusCode);
        }
    }

    private static async Task<IResult> ListRevisionsAsync(
        string serviceId,
        ConfigurationServiceDbContext database,
        CancellationToken cancellationToken) => Results.Ok(await database.Revisions
            .Where(item => item.ServiceId == serviceId && item.EnvironmentName == InstanceScope)
            .OrderByDescending(item => item.Revision)
            .Select(item => new { item.Id, item.Revision, item.Actor, item.ChangeNote, item.PublishedAt })
            .ToListAsync(cancellationToken));

    private static async Task<IResult> GetRevisionConfigurationAsync(
        string serviceId,
        int revision,
        ConfigurationServiceDbContext database,
        CancellationToken cancellationToken)
    {
        ConfigurationRevision? result = await database.Revisions.SingleOrDefaultAsync(
            item => item.ServiceId == serviceId && item.EnvironmentName == InstanceScope && item.Revision == revision,
            cancellationToken);
        return result is null ? Results.NotFound() : Results.Text(result.JsonDocument, "application/json");
    }

    private static async Task<IResult> RestoreAsync(
        string serviceId,
        int revision,
        PublishRequest request,
        ClaimsPrincipal user,
        ConfigurationOperations operations,
        CancellationToken cancellationToken)
    {
        PublishedConfiguration? restored = await operations.RestoreAsync(serviceId, InstanceScope, revision, Actor(user), request.ChangeNote, cancellationToken);
        return restored is null ? Results.NotFound() : Results.Ok(new { restored.ServiceId, restored.Revision, restored.ETag });
    }

    private static async Task<IResult> CreateApiKeyAsync(
        string serviceId,
        ApiKeyRequest request,
        ClaimsPrincipal user,
        ConfigurationServiceDbContext database,
        CancellationToken cancellationToken)
    {
        if (!await database.Services.AnyAsync(service => service.ServiceId == serviceId && service.Enabled, cancellationToken)
            || string.IsNullOrWhiteSpace(request.Name))
        {
            return Results.BadRequest(new { error = "An active service and key name are required." });
        }

        string apiKey = ApiKeyHasher.Generate();
        RuntimeApiKey newKey = new()
        {
            ServiceId = serviceId,
            EnvironmentName = InstanceScope,
            Name = request.Name,
            Hash = ApiKeyHasher.Hash(apiKey)
        };
        database.ApiKeys.Add(newKey);
        database.AuditEntries.Add(new ConfigurationAuditEntry
        {
            Actor = Actor(user),
            Action = "api-key.created",
            Target = $"{serviceId}/{request.Name}"
        });
        await database.SaveChangesAsync(cancellationToken);
        return Results.Created($"/api/v1/admin/services/{Uri.EscapeDataString(serviceId)}/api-keys", new { id = newKey.Id, apiKey });
    }

    private static async Task<IResult> ListApiKeysAsync(
        string serviceId,
        ConfigurationServiceDbContext database,
        CancellationToken cancellationToken) => Results.Ok(await database.ApiKeys
            .Where(key => key.ServiceId == serviceId && key.EnvironmentName == InstanceScope)
            .OrderByDescending(key => key.CreatedAt)
            .Select(key => new { key.Id, key.Name, key.CreatedAt, key.RevokedAt })
            .ToListAsync(cancellationToken));

    private static async Task<IResult> RevokeApiKeyAsync(
        Guid keyId,
        ClaimsPrincipal user,
        ConfigurationServiceDbContext database,
        CancellationToken cancellationToken)
    {
        RuntimeApiKey? key = await database.ApiKeys.SingleOrDefaultAsync(item => item.Id == keyId, cancellationToken);
        if (key is null)
        {
            return Results.NotFound();
        }

        if (key.RevokedAt is null)
        {
            key.RevokedAt = DateTimeOffset.UtcNow;
            database.AuditEntries.Add(new ConfigurationAuditEntry
            {
                Actor = Actor(user),
                Action = "api-key.revoked",
                Target = $"{key.ServiceId}/{key.Name}"
            });
            await database.SaveChangesAsync(cancellationToken);
        }

        return Results.NoContent();
    }

    private static async Task<IResult> CreateOperatorAsync(
        OperatorRequest request,
        ClaimsPrincipal user,
        ConfigurationServiceDbContext database,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Length > 120 || string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 12)
        {
            return Results.BadRequest(new { error = "Username is required; password must contain at least 12 characters." });
        }

        if (await database.OperatorAccounts.AnyAsync(account => account.Username == request.Username, cancellationToken))
        {
            return Results.Conflict(new { error = "An operator with this username already exists." });
        }

        (string salt, string hash) = OperatorPasswordHasher.Create(request.Password);
        database.OperatorAccounts.Add(new OperatorAccount { Username = request.Username, PasswordSalt = salt, PasswordHash = hash });
        database.AuditEntries.Add(new ConfigurationAuditEntry
        {
            Actor = Actor(user),
            Action = "operator.created",
            Target = request.Username
        });
        await database.SaveChangesAsync(cancellationToken);
        return Results.Created($"/api/v1/admin/operators/{Uri.EscapeDataString(request.Username)}", new { username = request.Username });
    }

    private static async Task<IResult> ImportSeedAsync(
        SeedBundle request,
        ClaimsPrincipal user,
        ConfigurationOperations operations,
        CancellationToken cancellationToken)
    {
        try
        {
            SeedImportResult result = await operations.ImportSeedAsync(request, Actor(user), cancellationToken);
            return result.AlreadyImported ? Results.Ok(result) : Results.Created($"/api/v1/admin/seed/{Uri.EscapeDataString(request.SeedId)}", result);
        }
        catch (ConfigurationOperationException exception)
        {
            return Results.Problem(exception.Message, statusCode: exception.StatusCode);
        }
    }

    private static string Actor(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";

    public sealed record LoginRequest(string Username, string Password);
    public sealed record ServiceRequest(string ServiceId, string DisplayName);
    public sealed record LayerAssignmentsRequest(IReadOnlyList<LayerAssignmentInput> Items, string? ChangeNote);
    public sealed record LayerOrderRequest(IReadOnlyList<Guid> LayerIds);
    public sealed record PublishRequest(string? ChangeNote);
    public sealed record ApiKeyRequest(string Name);
    public sealed record OperatorRequest(string Username, string Password);
}

public static class OperatorBootstrapper
{
    public static async Task EnsureBootstrapOperatorAsync(
        ConfigurationServiceDbContext database,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        string? username = configuration["Bootstrap:AdminUsername"];
        string? password = configuration["Bootstrap:AdminPassword"];
        if (string.IsNullOrWhiteSpace(username) && string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException("Set Bootstrap:AdminUsername and Bootstrap:AdminPassword through deployment configuration before starting the hosted configuration service.");
        }

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException("Both bootstrap operator settings are required.");
        }

        if (!await database.OperatorAccounts.AnyAsync(cancellationToken))
        {
            (string salt, string hash) = OperatorPasswordHasher.Create(password);
            database.OperatorAccounts.Add(new OperatorAccount { Username = username, PasswordSalt = salt, PasswordHash = hash });
            await database.SaveChangesAsync(cancellationToken);
        }
    }
}
