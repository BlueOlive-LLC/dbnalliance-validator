using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using DBNAlliance.Validation;
using DBNAlliance.Validation.Api;
using DBNAlliance.Validation.Api.Endpoints;
using DBNAlliance.Validation.Profiles;
using DBNAlliance.Validation.Schemas;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
#if API_DOCS
using Scalar.AspNetCore;
#endif

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------- configuration
builder.Services.AddOptions<ValidatorApiOptions>()
    .Bind(builder.Configuration.GetSection(ValidatorApiOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();
var settings = builder.Configuration.GetSection(ValidatorApiOptions.Section).Get<ValidatorApiOptions>() ?? new();

// ---------------------------------------------------------------- validator (singletons, built once)
builder.Services.AddSingleton(sp =>
{
    var o = sp.GetRequiredService<IOptions<ValidatorApiOptions>>().Value;
    return new RuleSetCatalog(o.RulesDirectory);
});
builder.Services.AddSingleton(sp =>
{
    var o = sp.GetRequiredService<IOptions<ValidatorApiOptions>>().Value;
    return new XsdSchemaProvider(o.SchemaDirectory, o.SchemaFiles);
});
builder.Services.AddSingleton(sp =>
{
    var o = sp.GetRequiredService<IOptions<ValidatorApiOptions>>().Value;
    return new DbnaValidator(
        sp.GetRequiredService<RuleSetCatalog>(),
        sp.GetRequiredService<XsdSchemaProvider>(),
        new ValidatorOptions { MaxDocumentBytes = o.MaxDocumentBytes, MaxFindings = o.MaxFindings });
});

// ---------------------------------------------------------------- HTTP
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    // Room for multipart framing around the largest accepted document.
    kestrel.Limits.MaxRequestBodySize = settings.MaxDocumentBytes + 64 * 1024;
});
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(form =>
    form.MultipartBodyLengthLimit = settings.MaxDocumentBytes + 64 * 1024);

builder.Services.ConfigureHttpJsonOptions(json =>
{
    json.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
});

builder.Services.AddProblemDetails();

builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limiter.AddPolicy(ValidationEndpoints.RateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = settings.RateLimitPermits,
                Window = TimeSpan.FromSeconds(settings.RateLimitWindowSeconds),
                QueueLimit = 0,
            }));
});

if (settings.AllowedOrigins.Length > 0)
{
    builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy
        .WithOrigins(settings.AllowedOrigins)
        .WithMethods("GET", "POST")
        .WithHeaders("Content-Type", "Accept")
        .WithExposedHeaders(ValidationEndpoints.ResultHeader)));
}

builder.Services.AddHealthChecks()
    .AddCheck<RulesHealthCheck>("rules", tags: ["ready"]);

#if API_DOCS
// OpenAPI document by Swashbuckle (ASP.NET Core 8 has no built-in document generator).
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(swagger => swagger.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
{
    Title = "DBNAlliance Document Validator",
    Version = RuleSetCatalog.LibraryVersion,
    Description =
        "Validates DBNAlliance documents against the official DBNAlliance business rules (Schematron) and, " +
        "when configured, the UBL 2.3 XML Schemas. Supports UBL 2.3 Core and Extended Invoice, Credit Note, " +
        "XHE 1.0 envelopes (including their payloads) and ISO 20022 remittance advice. " +
        "Send the XML as the request body or as a multipart file upload.",
    License = new() { Name = "Apache-2.0", Url = new Uri("https://www.apache.org/licenses/LICENSE-2.0") }
}));
#endif

var app = builder.Build();

// Fail at startup, not on the first request, if any rule set cannot be compiled.
var catalog = app.Services.GetRequiredService<RuleSetCatalog>();
app.Logger.LogInformation("Loaded {Count} DBNAlliance rule sets from {Repository} @ {Commit}",
    catalog.Count, catalog.Source.Repository, catalog.Source.Commit);

if (settings.TrustForwardedHeaders)
{
    var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
    forwarded.KnownNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use(SecurityHeaders.Apply);

if (settings.AllowedOrigins.Length > 0)
{
    app.UseCors();
}

app.UseRateLimiter();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapValidationEndpoints();
app.MapProfileEndpoints();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

#if API_DOCS
app.UseSwagger(swagger => swagger.RouteTemplate = "openapi/{documentName}.json"); // /openapi/v1.json
app.MapScalarApiReference("/docs", scalar => scalar
    .WithTitle("DBNAlliance Document Validator")
    .WithOpenApiRoutePattern("/openapi/{documentName}.json"));
// The API reference used to be at /scalar: keep old links working.
app.MapGet("/scalar/{**rest}", (string? rest) => Results.Redirect($"/docs/{rest}", permanent: true))
    .ExcludeFromDescription();
#endif

app.Run();

/// <summary>Ready when every published DBNAlliance rule set is compiled.</summary>
internal sealed class RulesHealthCheck(RuleSetCatalog catalog) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(catalog.Count > 0
            ? HealthCheckResult.Healthy($"{catalog.Count} rule sets loaded ({catalog.Source.Commit})")
            : HealthCheckResult.Unhealthy("No rule sets loaded."));
}

/// <summary>Exposed for integration tests.</summary>
public partial class Program;
