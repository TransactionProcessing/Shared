using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using TransactionProcessing.ApiDefaults;
using TransactionProcessing.CertificateDefaults;
using TransactionProcessing.ConfigurationService.Hosting;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureTransactionProcessingHttps();
bool reviewMode = builder.Configuration.GetValue<bool>("ReviewMode");

if (!reviewMode)
{
    string connectionString = builder.Configuration.GetConnectionString("ConfigurationService")
        ?? throw new InvalidOperationException("ConnectionStrings:ConfigurationService must be supplied outside the repository.");
    builder.Services.AddDbContext<ConfigurationServiceDbContext>(options => options.UseSqlServer(
        connectionString,
        sqlServer => sqlServer.MigrationsHistoryTable(ConfigurationDatabaseMigrator.HistoryTable)));
    builder.Services.AddScoped<ConfigurationOperations>();
}
else
{
    builder.Services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(
        new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
}
builder.Services.AddRazorPages(options =>
{
    if (!reviewMode)
    {
        options.Conventions.AuthorizeFolder("/");
        options.Conventions.AllowAnonymousToPage("/Login");
    }
});
builder.Services.AddApiDefaults(options =>
{
    options.Title = "Hosted Configuration Service";
    options.Description = "Manage and retrieve published service configuration.";
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "tp.configuration.operator";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Events.OnRedirectToLogin = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            }
            else
            {
                context.Response.Redirect($"/Login?returnUrl={Uri.EscapeDataString(context.Request.Path + context.Request.QueryString)}");
            }

            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("operator-login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
});
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
});
builder.Host.UseWindowsService();

WebApplication app = builder.Build();
app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseApiDefaults();
if (reviewMode)
{
    app.MapGet("/healthz", () => Results.Ok(new { status = "review-mode" }));
}
else
{
    app.MapGet("/healthz", async (ConfigurationServiceDbContext database, CancellationToken cancellationToken) =>
        await database.Database.CanConnectAsync(cancellationToken) ? Results.Ok(new { status = "ready" }) : Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
    app.MapConfigurationApi();
}
app.MapRazorPages();

if (!reviewMode)
{
    await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
    ConfigurationServiceDbContext database = scope.ServiceProvider.GetRequiredService<ConfigurationServiceDbContext>();
    await ConfigurationDatabaseMigrator.MigrateAsync(database, CancellationToken.None);
    await OperatorBootstrapper.EnsureBootstrapOperatorAsync(database, builder.Configuration, CancellationToken.None);
}

await app.RunAsync();

