using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using MiniVault.Coordinator.Api.Endpoints;
using MiniVault.Coordinator.Application.Auth;
using MiniVault.Coordinator.Application.Dashboard;
using MiniVault.Coordinator.Application.Directories;
using MiniVault.Coordinator.Application.Files;
using MiniVault.Coordinator.Application.Maintenance;
using MiniVault.Coordinator.Application.Metrics;
using MiniVault.Coordinator.Application.Nodes;
using MiniVault.Coordinator.Application.Replication;
using MiniVault.Coordinator.Background;
using MiniVault.Coordinator.Components;
using MiniVault.Coordinator.Configuration;
using MiniVault.Coordinator.Domain.Users;
using MiniVault.Coordinator.Hubs;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Coordinator.Infrastructure.StorageNodeClients;
using MiniVault.Coordinator.Security;

namespace MiniVault.Coordinator;

/// <summary>Builds the Coordinator host so tests can run it in-process on an ephemeral port.</summary>
public static class CoordinatorApp
{
    public static async Task<WebApplication> BuildAsync(
        string[] args,
        Action<WebApplicationBuilder>? configure = null,
        string? contentRoot = null,
        string? url = null,
        CancellationToken cancellationToken = default)
    {
        var options = new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = contentRoot,
        };

        var builder = WebApplication.CreateBuilder(options);
        if (url is not null)
        {
            builder.Configuration["urls"] = url;
        }

        configure?.Invoke(builder);
        ConfigureServices(builder);

        var app = builder.Build();
        await app.Services.InitializeDatabaseAsync(cancellationToken);
        ConfigurePipeline(app);
        return app;
    }

    private static void ConfigureServices(WebApplicationBuilder builder)
    {
        builder.Services
            .AddOptions<ClusterOptions>()
            .Bind(builder.Configuration.GetSection(ClusterOptions.SectionName))
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<ClusterOptions>, ClusterOptionsValidator>();

        builder.Services
            .AddOptions<JwtOptions>()
            .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>();

        builder.Services
            .AddOptions<AdminOptions>()
            .Bind(builder.Configuration.GetSection(AdminOptions.SectionName))
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<AdminOptions>, AdminOptionsValidator>();

        builder.Services
            .AddOptions<MonitoringOptions>()
            .Bind(builder.Configuration.GetSection(MonitoringOptions.SectionName))
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<MonitoringOptions>, MonitoringOptionsValidator>();

        var jwt = new JwtOptions();
        builder.Configuration.GetSection(JwtOptions.SectionName).Bind(jwt);
        if (jwt.SigningKey.Length < 32)
        {
            throw new InvalidOperationException(
                "Jwt:SigningKey must be at least 32 characters. Configure it with user secrets or environment variables.");
        }

        var connectionString = builder.Configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Default must name the PostgreSQL metadata database, "
                + "for example 'Host=localhost;Database=minivault;Username=minivault;Password=...'.");
        }

        var maxFileSizeBytes = builder.Configuration.GetValue(
            "Cluster:MaxFileSizeBytes",
            10L * 1024 * 1024 * 1024);
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = maxFileSizeBytes + (1024 * 1024);
        });

        builder.Services.AddDbContextFactory<CoordinatorDbContext>(
            options => options.UseNpgsql(connectionString));

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        builder.Services.AddSingleton<TokenService>();
        builder.Services.AddSingleton<NodeTransfer>();
        builder.Services.AddSingleton<DashboardNotifier>();

        builder.Services.AddScoped<AuthService>();
        builder.Services.AddScoped<AdminSeeder>();
        builder.Services.AddScoped<DirectoryService>();
        builder.Services.AddScoped<UploadService>();
        builder.Services.AddScoped<FileService>();
        builder.Services.AddScoped<FileDeletionService>();
        builder.Services.AddScoped<VaultFileTransferService>();
        builder.Services.AddScoped<NodeRegistry>();
        builder.Services.AddScoped<MetricsService>();
        builder.Services.AddScoped<RepairService>();
        builder.Services.AddScoped<CleanupService>();
        builder.Services.AddScoped<DashboardQueryService>();

        builder.Services.AddHostedService<NodeMonitorService>();
        builder.Services.AddHostedService<RepairBackgroundService>();
        builder.Services.AddHostedService<CleanupBackgroundService>();

        builder.Services.AddSignalR(options =>
        {
            // Blazor Server streams browser uploads through the circuit; the default 32 KB
            // message limit is too small for the InputFile transfer chunks, and the previous
            // 1 MiB cap rejected larger uploads outright, so allow up to the configured maximum.
            options.MaximumReceiveMessageSize = maxFileSizeBytes;
        });
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddCascadingAuthenticationState();

        builder.Services.AddVaultAuthentication(jwt);
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("AdminOnly", policy => policy.RequireRole("Admin"));
        });

        builder.Services.AddRateLimiter(options =>
        {
            var authPermitLimit = builder.Configuration.GetValue("RateLimiting:AuthPermitLimit", 10);
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("auth", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = authPermitLimit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true,
                    }));
        });

        builder.Services.AddProblemDetails();
        builder.Services.AddOpenApi();
    }

    private static void ConfigurePipeline(WebApplication app)
    {
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.UseAntiforgery();

        app.MapStaticAssets(
            $"{typeof(CoordinatorApp).Assembly.GetName().Name}.staticwebassets.endpoints.json");
        app.MapOpenApi();

        app.MapHealthEndpoints();
        app.MapAuthEndpoints();
        app.MapDirectoryEndpoints();
        app.MapFileEndpoints();
        app.MapClusterEndpoints();
        app.MapDashboardAuthEndpoints();

        app.MapHub<DashboardHub>("/hubs/dashboard");
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
    }
}