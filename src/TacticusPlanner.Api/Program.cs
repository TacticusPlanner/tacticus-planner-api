using System.Text.Json.Serialization;
using FastEndpoints;
using FastEndpoints.OpenApi;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using TacticusPlanner.Api;
using TacticusPlanner.Api.Features;
using TacticusPlanner.Api.Features.AccountManagement;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.ConnectedApps;
using TacticusPlanner.Api.Features.EventShopPlans;
using TacticusPlanner.Api.Features.FeatureFlags;
using TacticusPlanner.Api.Features.Goals;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Api.Features.GuildWars;
using TacticusPlanner.Api.Features.LegendaryEventPlans;
using TacticusPlanner.Api.Features.PlayerData;
using TacticusPlanner.Api.Features.Projects;
using TacticusPlanner.Api.Features.RosterSnapshots;
using TacticusPlanner.Api.Features.ShareLinks;
using TacticusPlanner.Api.Features.StagingTransfer;
using TacticusPlanner.Api.Features.TacticusIntegration;
using TacticusPlanner.Api.Features.Teams;
using TacticusPlanner.Api.Features.UpstreamRateLimiting;
using TacticusPlanner.Api.Features.UserJot;
using TacticusPlanner.Api.Features.V1Import;
using TacticusPlanner.Api.Http;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;
using TacticusPlanner.Persistence.Encryption;
using TacticusPlanner.Persistence.Interceptors;
using TacticusPlanner.ServiceDefaults;
using TacticusPlanner.TacticusApi;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<EntityMetadataInterceptor>();
builder.AddNpgsqlDbContext<PlannerDbContext>("planner-db");
builder.Services.ConfigureDbContext<PlannerDbContext>((sp, options) =>
{
    options.AddInterceptors(sp.GetRequiredService<EntityMetadataInterceptor>());
    options.UseSnakeCaseNamingConvention();
    // One span event per database call, exported as a log row: over 80% of prod's AppTraces, and the span's
    // own duration already covers it.
    options.UseNpgsql(npgsql => npgsql.ConfigureDataSource(
        dataSource => dataSource.ConfigureTracing(tracing => tracing.EnableFirstResponseEvent(false))));
});

// The build-time OpenAPI tool starts the host only to inspect endpoint metadata and has no database
// connection. Every actual API host, in every environment, registers the migration startup service.
var processAssembly = Path.GetFileName(Environment.GetCommandLineArgs()[0]);
var isOpenApiDocumentGeneration = processAssembly.StartsWith(
    "GetDocument.",
    StringComparison.OrdinalIgnoreCase
);
if (!isOpenApiDocumentGeneration)
{
    builder.Services.AddHostedService<DatabaseMigrationHostedService>();
}

// One problem-details shape for every error (api-error-contract): see ApiProblems.
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context => ApiProblems.Complete(context.ProblemDetails, context.HttpContext));
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
var columnEncryptionOptions = builder.Services
    .AddOptions<ColumnEncryptionOptions>()
    .Bind(builder.Configuration.GetSection(ColumnEncryptionOptions.SectionName))
    .Validate(options => options.IsValid(), ColumnEncryptionOptions.ValidationFailureMessage);
if (!isOpenApiDocumentGeneration)
{
    columnEncryptionOptions.ValidateOnStart();
}

builder.Services.AddSingleton<IColumnEncryptionService, AesGcmColumnEncryptionService>();
builder.Services.AddSingleton<IColumnHashService, HmacColumnHashService>();
builder.Services.AddGameCatalog();
builder.Services.AddTacticusApi(builder.Configuration["TacticusApi:BaseUrl"]);

// Each feature slice owns the services it needs — see each Features/*/DependencyInjection.cs.
builder.Services.AddAccountManagementFeature(builder.Configuration);
builder.Services.AddAnalyticsFeature(builder.Configuration, validateOnStart: !isOpenApiDocumentGeneration);
builder.Services.AddAuthFeature(builder.Configuration, builder.Environment);
builder.Services.AddConnectedAppsFeature(builder.Configuration, builder.Environment);
builder.AddFeatureFlagsFeature();
builder.Services.AddEventShopPlansFeature();
builder.Services.AddGoalsFeature();
builder.Services.AddGuildsFeature(builder.Environment, builder.Configuration);
builder.Services.AddGuildWarsFeature();
builder.Services.AddLegendaryEventPlansFeature();
builder.Services.AddPlayerDataFeature();
builder.Services.AddProjectsFeature();
builder.Services.AddRosterSnapshotsFeature(builder.Configuration);
builder.Services.AddShareLinksFeature(builder.Configuration);
builder.Services.AddStagingTransferFeature(builder.Configuration);
builder.Services.AddTacticusIntegrationFeature();
builder.Services.AddTeamsFeature(builder.Configuration);
builder.Services.AddUpstreamRateLimiting(builder.Configuration);
builder.Services.AddUserJotFeature(builder.Configuration, validateOnStart: !isOpenApiDocumentGeneration);
builder.Services.AddV1ImportFeature(builder.Configuration);

// OpenAPI is generated by FastEndpoints (FastEndpoints.OpenApi), which wires the FastEndpoints metadata
// and transformers into the Microsoft.AspNetCore.OpenApi pipeline. Per-endpoint summaries come from each
// endpoint's Configure()/Summary(), so there is no hand-maintained route-description table here.
// Enum-typed contract fields go on the wire as their PascalCase names (the same strings ToString() gave),
// read case-insensitively; numbers are refused. FastEndpoints and the OpenAPI pipeline both build on these
// options, so the document lists each enum's values (openapi-contract).
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));

builder.Services
    .AddFastEndpoints()
    .OpenApiDocument(options =>
    {
        options.DocumentName = "v1";
        options.Title = "Tacticus Planner API";
        options.Version = "v1";
        options.EnableJWTBearerAuth = true;
        // Schema names are the client's generated type names (openapi-contract); the collision test guards uniqueness.
        options.ShortSchemaNames = true;
        options.ConfigureOpenApi = openApi => openApi
            .MapVogenTypesInVogenOpenApiMarkers()
            .AddDocumentTransformer((document, _, _) =>
        {
            ProblemDetailsOpenApi.Apply(document);
            NullableReferenceOpenApi.Apply(document);
            return Task.CompletedTask;
        });
    });

var allowedOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .Get<string[]>() ?? [];

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        if (allowedOrigins.Length > 0)
        {
            // ETag is not a CORS-safelisted response header: without exposing it the client cannot read
            // it back, never sends If-None-Match, and re-reads the full game catalog manifest every launch.
            // Without a preflight max age Chrome re-sends OPTIONS after 5s; preflights were ~40% of prod
            // traffic. 2h is Chrome's cap (Firefox allows 24h). Retry-After is not safelisted either: without
            // exposing it the client cannot tell the user how long a 429 lasts.
            policy
                .WithOrigins(allowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                // The session cookie (sign-in-sessions); only the origins above may send it.
                .AllowCredentials()
                .WithExposedHeaders("ETag", "Retry-After", PurgeAccountEndpoint.SignInAccountDeletedHeader)
                .SetPreflightMaxAge(TimeSpan.FromHours(2));
        }
    });
});

var app = builder.Build();
RuntimeInfoLog.Write(app.Logger);

app.UseResponseCompression();
app.UseExceptionHandler();
// Empty-bodied framework errors (routing 404/405, authentication 401, authorization 403) get the shared problem
// body; headers such as Allow and WWW-Authenticate are kept.
app.UseStatusCodePages();
app.UseCors("Frontend");
app.UseFeatureFlags();
app.UseConnectedAppsGate();
app.UseAuthentication();
app.UseAuthorization();
app.UseFastEndpoints(options =>
{
    options.Endpoints.RoutePrefix = "api/v1";
    options.Errors.ContentType = ApiProblems.ContentType;
    options.Errors.ResponseBuilder = ApiProblems.FromFailures;

    // Every endpoint defaults to the authenticated AccessAsUser policy; public endpoints (e.g. the static
    // game-catalog data) opt out with AllowAnonymous() in their own Configure(), which the authorization
    // middleware honours over the applied policy.
    //
    // CurrentUserPreProcessor also runs for every endpoint (including anonymous ones — it no-ops when the
    // request isn't authenticated), resolving the caller's iss/sub claims and profile id exactly
    // once per request into CurrentUserState, instead of every endpoint re-deriving them itself.
    options.Endpoints.Configurator = endpoint =>
    {
        endpoint.Policies(AuthorizationPolicies.AccessAsUser);
        endpoint.PreProcessor<CurrentUserPreProcessor>(Order.Before);
        endpoint.PreProcessor<UpstreamRateLimitPreProcessor>(Order.Before);
    };
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
    app.MapScalarApiReference("/docs", options =>
    {
        options.WithTitle("Tacticus Planner API");
        options.WithOpenApiRoutePattern("/openapi/{documentName}.json");
    }).AllowAnonymous();
}

app.MapConnectedApps();
app.MapDefaultEndpoints();
app.MapRobotsTxt();

// Read the game catalog compiled into TacticusPlanner.GameCatalog at startup (rather than on the first catalog
// request). Bad catalog data already failed the build.
_ = app.Services.GetRequiredService<IGameCatalogProvider>();

app.Run();

public partial class Program;
