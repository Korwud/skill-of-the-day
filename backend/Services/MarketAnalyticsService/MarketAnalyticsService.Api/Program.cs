using System.Text.Json;
using System.Net.Sockets;
using Core.Observability;
using FluentMigrator.Runner;
using MarketAnalyticsService.Application.Interfaces;
using MarketAnalyticsService.Infrastructure.Clients;
using MarketAnalyticsService.Infrastructure.Configurations;
using MarketAnalyticsService.Application.Services;
using Npgsql;
using MarketAnalyticsService.Domain;
using MarketAnalyticsService.Infrastructure.Initialization;

if (args.Contains("--healthcheck"))
{
    try
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        Environment.ExitCode = (await client.GetAsync("http://127.0.0.1:8080/health/ready")).IsSuccessStatusCode ? 0 : 1;
    }
    catch { Environment.ExitCode = 1; }
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddMarketAnalysisInfrastructure(builder.Configuration);
builder.AddServiceTelemetry("market-analytics-service");
builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var address = builder.Configuration["Hh:BaseUrl"] ?? "https://api.hh.ru/";
if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
    !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
    throw new InvalidOperationException("Hh:BaseUrl must be an HTTP(S) URL without credentials, query or fragment.");
void ConfigureHh(HttpClient client)
{
    client.BaseAddress = new Uri(address.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(30);
    client.MaxResponseContentBufferSize = 16_000_000;
    client.DefaultRequestHeaders.Add("User-Agent", builder.Configuration["Hh:UserAgent"] ?? "skill-of-the-day/1.0");
}
builder.Services.AddHttpClient<IDirectionClient, DirectionClient>(ConfigureHh);
builder.Services.AddHttpClient<IRegionClient, RegionClient>(ConfigureHh);
foreach (var (name, key, fallback) in new[] {
    ("market-vacancies", "Vacancies:Address", "http://vacancy-service:8080/"),
    ("market-skills", "Skills:Address", "http://skill-service:8080/") })
{
    var source = builder.Configuration[key] ?? fallback;
    if (!Uri.TryCreate(source, UriKind.Absolute, out var sourceUri) || sourceUri.Scheme is not ("http" or "https") ||
        !string.IsNullOrEmpty(sourceUri.UserInfo) || !string.IsNullOrEmpty(sourceUri.Query) || !string.IsNullOrEmpty(sourceUri.Fragment))
        throw new InvalidOperationException($"{key} must be an HTTP(S) URL without credentials, query or fragment.");
    builder.Services.AddHttpClient(name, client =>
    {
        client.BaseAddress = new Uri(source.TrimEnd('/') + "/");
        client.Timeout = TimeSpan.FromSeconds(8);
        client.MaxResponseContentBufferSize = 32_000_000;
    });
}
builder.Services.AddScoped<IMarketSource, HttpMarketSource>();
builder.Services.AddScoped<MarketService>();

var app = builder.Build();
if (args.Contains("--migrate") || builder.Configuration.GetValue("MarketAnalytics:AutoMigrate", false))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<IMigrationRunner>().MigrateUp();
    if (args.Contains("--migrate")) return;
}
app.UseServiceRequestLogging();
app.UseExceptionHandler();
app.Use(async (http, next) =>
{
    http.Response.Headers.CacheControl = "no-store";
    try { await next(); }
    catch (MarketUnavailableException error)
    {
        await Results.Problem(statusCode: 503, title: error.Message).ExecuteAsync(http);
    }
    catch (RegionCatalogUnavailableException error)
    {
        await Results.Problem(statusCode: 503, title: error.Message).ExecuteAsync(http);
    }
    catch (Exception error) when (error is NpgsqlException or SocketException or TimeoutException)
    {
        app.Logger.LogError(error, "Dictionary database unavailable");
        await Results.Problem(statusCode: 503, title: "Хранилище справочников временно недоступно.").ExecuteAsync(http);
    }
    catch (Exception error) when (error is HttpRequestException or JsonException or InvalidDataException ||
                                  error is OperationCanceledException && !http.RequestAborted.IsCancellationRequested)
    {
        app.Logger.LogWarning("Dictionary source unavailable or invalid: {ErrorType}", error.GetType().Name);
        await Results.Problem(statusCode: 502, title: "Не удалось загрузить корректный справочник HH.").ExecuteAsync(http);
    }
});
app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));
app.MapGet("/health/dictionaries", async (DictionaryInitializer initializer, CancellationToken cancellation) =>
{
    var status = await initializer.StatusAsync(cancellation);
    return Results.Json(new { status = status.Ready ? "ready" : "pending", status.Regions, status.Directions, status.RegionHierarchyReady },
        statusCode: status.Ready ? 200 : 503);
}).WithSummary("Готовность и количество записей справочников HH.");
app.MapGet("/market/regions", async (HttpRequest request, IRegionRepository repository, CancellationToken cancellation) =>
    request.Query.Count > 0 ? Results.Problem(statusCode: 400, title: "Справочник регионов не принимает параметры.") :
    Results.Ok(await repository.CatalogAsync(cancellation))).WithSummary("Полный справочник HH: ID, страна, область и город.");
// Read-only service-to-service resolution. Gateway does not expose /internal.
app.MapPost("/internal/regions/resolve", async (ResolveRegionsRequest request, IRegionRepository repository, CancellationToken cancellation) =>
    !RegionSelections.Valid(request.Regions) ? Results.Problem(statusCode: 400, title: "Выберите до 50 регионов.") :
    Results.Ok(await repository.ResolveAsync(request.Regions!, cancellation)));
app.MapGet("/health/ready", async (NpgsqlDataSource database, CancellationToken cancellation) =>
{
    await using var connection = await database.OpenConnectionAsync(cancellation);
    await using var command = new NpgsqlCommand("""
        SELECT to_regclass('dictionary.regions') IS NOT NULL AND to_regclass('dictionary.directions') IS NOT NULL
            AND to_regclass('dictionary.region_catalog_state') IS NOT NULL
        """, connection);
    return await command.ExecuteScalarAsync(cancellation) is true
        ? Results.Ok(new { status = "ready" }) : Results.StatusCode(503);
});
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.MapControllers();
await app.RunAsync();
