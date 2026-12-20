using Azure.Monitor.OpenTelemetry.AspNetCore;
using Inventory.Api.Deployment;
using Inventory.Core;
using Inventory.Core.Aggregation;
using Inventory.Infrastructure;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Resources;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

// Every error this service returns, expected or not, has the same RFC 9457 problem+json shape.
builder.Services.AddProblemDetails();

// Business logic: knows nothing about HTTP, depends only on IInventoryRecordSource.
builder.Services.AddSingleton<InventoryAggregator>();
builder.Services.AddSingleton<InventoryReportService>();
builder.Services.AddSingleton<CategoryNormalizer>();
builder.Services.AddSingleton<CategoryNormalizationService>();

// Upstream access: HTTP client, resilience, paging, verification and caching behind IInventoryRecordSource.
// Its options are validated at startup, so a missing API key stops the application here.
builder.Services.AddInventoryInfrastructure(builder.Configuration);

// Which build is running in which slot: served at /api/deployment and stamped on all telemetry.
var deployment = DeploymentInfo.From(builder.Configuration, builder.Environment, typeof(Program).Assembly);
builder.Services.AddSingleton(deployment);

// Telemetry goes to Application Insights only where a connection string is configured (App Service
// sets it). Locally and in tests there is none, so nothing is sent anywhere.
if (!string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    builder.Services.AddOpenTelemetry()
        .UseAzureMonitor()
        .ConfigureResource(resource => resource
            .AddService(serviceName: "inventory-api", serviceVersion: deployment.Version)
            .AddAttributes(
            [
                new KeyValuePair<string, object>("deployment.slot", deployment.Slot),
                new KeyValuePair<string, object>("deployment.environment", deployment.Environment),
            ]));

    // App Service probes /healthz every minute; those requests would only bury the real ones.
    // The exporter doesn't copy resource attributes onto requests, so each request carries the slot
    // itself and shows up as customDimensions["deployment.slot"].
    builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
    {
        options.Filter = context => !context.Request.Path.StartsWithSegments("/healthz", StringComparison.OrdinalIgnoreCase);
        options.EnrichWithHttpRequest = (activity, _) => activity.SetTag("deployment.slot", deployment.Slot);
    });
}

// Liveness only: it does not call the upstream, so a slot is not judged unhealthy for someone else's outage.
builder.Services.AddHealthChecks();

// The browser front end is served from another origin. Only the origins listed in configuration
// may read responses, and only with GET: this API has nothing else.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy.WithOrigins(allowedOrigins).WithMethods("GET")));

var app = builder.Build();

// Last line of defence. Expected failures are returned as values and mapped in the controller;
// this only catches bugs, and answers with a problem response that carries no exception detail.
app.UseExceptionHandler();

// Gives bodiless error responses (such as a 404 for an unknown route) a problem body too.
app.UseStatusCodePages();

app.UseCors();

app.MapHealthChecks("/healthz");
app.MapControllers();

app.Run();
