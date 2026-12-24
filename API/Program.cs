using App.API.Authentication;
using App.API.Hosting;
using App.API.Http;
using App.API.Hubs;
using App.API.Mcp;
using App.API.Security;
using App.Core;
using App.Core.Authentication;
using App.Core.Coach;
using App.Core.Scheduling;
using App.Data;
using App.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Events;
using TylerSmart.Lenser.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

ApiBuildVersion.Initialize(builder.Configuration["App:Version"]);

builder.Host.UseSerilog(
    (context, services, configuration) =>
        configuration
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
);

builder.Services.AddProblemDetails();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IClientTimeZoneAccessor, HttpContextClientTimeZoneAccessor>();
builder.Services.AddControllers();
builder.Services.AddSignalR();
builder.Services.AddSingleton<ICoachRealtimeNotifier, SignalRCoachRealtimeNotifier>();

var allowedCorsOrigins = builder
    .Configuration.GetSection("Cors:AllowedOrigins")
    .GetChildren()
    .Select(c => c.Value)
    .Where(v => !string.IsNullOrWhiteSpace(v))
    .Select(v => v!.Trim().TrimEnd('/'))
    .ToHashSet(StringComparer.OrdinalIgnoreCase);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy
            .SetIsOriginAllowed(origin =>
            {
                var normalizedOrigin = origin.TrimEnd('/');
                if (allowedCorsOrigins.Contains(normalizedOrigin))
                {
                    return true;
                }

                if (
                    (
                        builder.Environment.IsDevelopment()
                        || builder.Environment.IsEnvironment("Testing")
                    ) && Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                )
                {
                    return DevCorsOriginValidator.IsAllowedDevelopmentOrigin(uri);
                }

                return false;
            })
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var openApiEnabled =
    builder.Configuration.GetValue<bool?>("OpenApi:Enabled")
    ?? (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"));

if (openApiEnabled)
{
    builder.Services.AddOpenApi(
        "v1",
        options =>
        {
            options.AddDocumentTransformer(
                (document, context, cancellationToken) =>
                {
                    document.Info.Title = builder.Configuration["App:Name"] ?? "App";
                    document.Info.Version = "v1";
                    document.Servers = [new OpenApiServer { Url = "/api" }];
                    document.Components ??= new OpenApiComponents();
                    document.Components.SecuritySchemes = new Dictionary<
                        string,
                        IOpenApiSecurityScheme
                    >
                    {
                        ["Bearer"] = new OpenApiSecurityScheme
                        {
                            Type = SecuritySchemeType.Http,
                            Scheme = "bearer",
                            BearerFormat = "JWT",
                            Description =
                                "JWT Authorization header using the Bearer scheme. Enter your JWT token to authorize requests across all endpoints.",
                        },
                    };

                    var oidcOptions = builder
                        .Configuration.GetSection(OidcOptions.SectionName)
                        .Get<OidcOptions>();

                    if (oidcOptions?.Enabled == true)
                    {
                        var authEndpoint = !string.IsNullOrWhiteSpace(
                            oidcOptions.AuthorizationEndpoint
                        )
                            ? oidcOptions.AuthorizationEndpoint
                            : (
                                !string.IsNullOrWhiteSpace(oidcOptions.Authority)
                                    ? $"{oidcOptions.Authority}/o/oauth2/v2/auth"
                                    : null
                            );

                        var tokenEndpoint = !string.IsNullOrWhiteSpace(oidcOptions.TokenEndpoint)
                            ? oidcOptions.TokenEndpoint
                            : (
                                !string.IsNullOrWhiteSpace(oidcOptions.Authority)
                                    ? $"{oidcOptions.Authority}/token"
                                    : null
                            );

                        if (
                            Uri.TryCreate(authEndpoint, UriKind.Absolute, out var authUri)
                            && Uri.TryCreate(tokenEndpoint, UriKind.Absolute, out var tokenUri)
                        )
                        {
                            document.Components.SecuritySchemes["OAuth2"] =
                                new OpenApiSecurityScheme
                                {
                                    Type = SecuritySchemeType.OAuth2,
                                    Description =
                                        $"{oidcOptions.ProviderName} OAuth2 / OIDC authentication flow.",
                                    Flows = new OpenApiOAuthFlows
                                    {
                                        AuthorizationCode = new OpenApiOAuthFlow
                                        {
                                            AuthorizationUrl = authUri,
                                            TokenUrl = tokenUri,
                                            Scopes = new Dictionary<string, string>
                                            {
                                                ["openid"] = "OpenID Connect",
                                                ["profile"] = "User Profile",
                                                ["email"] = "User Email",
                                            },
                                        },
                                    },
                                };
                        }
                    }

                    return Task.CompletedTask;
                }
            );

            options.AddOperationTransformer(
                (operation, context, cancellationToken) =>
                {
                    var metadata = context.Description.ActionDescriptor.EndpointMetadata;
                    var hasAuthorize = metadata.OfType<AuthorizeAttribute>().Any();
                    var allowAnonymous = metadata.OfType<AllowAnonymousAttribute>().Any();

                    if (hasAuthorize && !allowAnonymous)
                    {
                        operation.Security ??= [];
                        operation.Security.Add(
                            new OpenApiSecurityRequirement
                            {
                                [new OpenApiSecuritySchemeReference("Bearer", null, null)] = [],
                            }
                        );
                    }

                    return Task.CompletedTask;
                }
            );
        }
    );
}

builder.Services.AddAppForwardedHeaders(builder.Configuration);
builder.Services.AddAppRateLimiting(builder.Configuration);

builder.Services.AddCoreServices();
builder.Services.AddInfrastructureServices(builder.Configuration);
builder.Services.AddDataServices(builder.Configuration);
builder.Services.AddDataProtection().SetApplicationName("Coach");
builder.Services.AddSingleton<SqlDataProtectionXmlRepository>();
builder.Services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(
    sp => new ConfigureOptions<KeyManagementOptions>(options =>
    {
        options.XmlRepository = sp.GetRequiredService<SqlDataProtectionXmlRepository>();
    })
);
builder.Services.AddSingleton<ICalendarSecretProtector, DataProtectionCalendarSecretProtector>();
builder.Services.AddAppAuthentication(builder.Configuration);
builder.Services.AddAppMcpServer(builder.Configuration);
builder.AddLenser(options =>
{
    options.AppVersion = ApiBuildVersion.Info.Version;
});

// Every other Angular asset is content-hashed and safe to cache forever, while index.html,
// the web manifest, and Angular Service Worker control files keep their names across deploys.
// Without no-cache headers, clients or reverse proxies can serve stale manifests/SW scripts.
// Applies to UseStaticFiles and MapFallbackToFile, which both read these options.
builder.Services.Configure<StaticFileOptions>(options =>
{
    options.ContentTypeProvider = SpaHosting.CreateContentTypeProvider();
    options.OnPrepareResponse = context =>
    {
        if (SpaHosting.ShouldDisableCache(context.File.Name))
        {
            context.Context.Response.Headers.CacheControl = "no-cache, must-revalidate";
        }
    };
});

var app = builder.Build();

if (app.Environment.IsProduction())
{
    JwtSecretValidator.EnsureValidProductionSecret(
        app.Configuration[$"{JwtOptions.SectionName}:Secret"]
    );
}

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (db.Database.IsRelational())
    {
        db.Database.Migrate();
    }
}

app.UseForwardedHeaders();

app.UseSerilogRequestLogging(options =>
{
    options.MessageTemplate =
        "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";

    options.GetLevel = (httpContext, _, exception) =>
        exception is not null
        || httpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError
            ? LogEventLevel.Error
        : httpContext.Response.StatusCode >= StatusCodes.Status400BadRequest ? LogEventLevel.Warning
        : HttpMethods.IsGet(httpContext.Request.Method)
        || httpContext.Request.Path.StartsWithSegments("/api/_lenser")
            ? LogEventLevel.Debug
        : LogEventLevel.Information;

    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        diagnosticContext.Set("TraceIdentifier", httpContext.TraceIdentifier);
        diagnosticContext.Set("RequestHost", httpContext.Request.Host.Value);
        diagnosticContext.Set("RequestScheme", httpContext.Request.Scheme);
    };
});

app.UseMiddleware<ApiVersionHeaderMiddleware>();
app.UseExceptionHandler();

var hasHttpsUrl =
    builder
        .Configuration["ASPNETCORE_URLS"]
        ?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Any(url => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) == true;

if (hasHttpsUrl)
{
    app.UseHttpsRedirection();
}

var serveSpa = SpaHosting.HasIndexHtml(app.Environment.WebRootPath);
if (serveSpa)
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

if (openApiEnabled)
{
    app.MapOpenApi("/api/openapi/{documentName}.json").AllowAnonymous();

    app.MapScalarApiReference(
            "/api/scalar",
            options =>
            {
                options.WithOpenApiRoutePattern("/api/openapi/{documentName}.json");
                options.WithTitle(builder.Configuration["App:Name"] ?? "App");
                options.PersistentAuthentication = true;
                options.Authentication = new ScalarAuthenticationOptions
                {
                    PreferredSecuritySchemes = ["Bearer"],
                };

                var oidcConfig = builder
                    .Configuration.GetSection(OidcOptions.SectionName)
                    .Get<OidcOptions>();

                if (oidcConfig?.Enabled == true)
                {
                    options.AddAuthorizationCodeFlow(
                        "OAuth2",
                        flow =>
                        {
                            flow.ClientId = oidcConfig.ClientId;
                            flow.SelectedScopes = ["openid", "profile", "email"];
                            flow.Pkce = Pkce.Sha256;
                        }
                    );
                }
            }
        )
        .AllowAnonymous();
}

app.UseCors();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapGroup("/api").MapControllers();
app.MapHub<CoachHub>("/api/hubs/coach");

app.MapGet("/version", () => Results.Ok(ApiBuildVersion.Info))
    .AllowAnonymous()
    .ExcludeFromDescription();

app.MapPost("/api/_lenser/ingest", () => Results.Accepted())
    .AllowAnonymous()
    .RequireRateLimiting(RateLimitPolicies.TelemetryIngest)
    .ExcludeFromDescription();

app.MapMcpOAuthDiscoveryEndpoints();

app.MapMcp("/api/mcp")
    .RequireAuthorization(
        App.API.Authentication.AuthenticationServiceCollectionExtensions.McpAuthorizationPolicy
    )
    .RequireRateLimiting(RateLimitPolicies.Mcp)
    .ExcludeFromDescription();

app.MapMethods(
        "/api/mcp",
        [HttpMethods.Get, HttpMethods.Head, HttpMethods.Delete],
        (HttpContext context) =>
        {
            context.Response.Headers.Allow = HttpMethods.Post;
            return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
        }
    )
    .RequireAuthorization(
        App.API.Authentication.AuthenticationServiceCollectionExtensions.McpAuthorizationPolicy
    )
    .RequireRateLimiting(RateLimitPolicies.Mcp)
    .ExcludeFromDescription();

app.MapFallback("/api/{**unmatched}", () => Results.NotFound()).ExcludeFromDescription();

if (serveSpa)
{
    app.MapFallbackToFile("index.html");
}

app.Run();

public partial class Program;
