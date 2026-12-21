using FluentMigrator.Runner;
using Microsoft.OpenApi;
using Npgsql;
using Core.Observability;
using VacancyService.Application.Interfaces;
using VacancyService.Application.Services;
using VacancyService.Domain.Models;
using VacancyService.Infrastructure.Configurations;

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
Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;
builder.AddServiceTelemetry("vacancy-service");
builder.Services.AddVacancyInfrastructure(builder.Configuration);
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "Навык дня — Vacancy Service", Version = "v1" });
    options.DocInclusionPredicate((_, description) => description.RelativePath?.StartsWith("vacancies/") == true);
});
var app = builder.Build();
if (args.Contains("--migrate") || builder.Configuration.GetValue("Vacancy:AutoMigrate", false))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<IMigrationRunner>().MigrateUp();
    if (args.Contains("--migrate")) return;
}
app.UseServiceRequestLogging();
app.UseExceptionHandler(new ExceptionHandlerOptions { StatusCodeSelector = error => error is BadHttpRequestException bad ? bad.StatusCode : 500 });
app.Use(async (http, next) =>
{
    http.Response.Headers.CacheControl = "no-store";
    try { await next(); }
    catch (NpgsqlException error)
    {
        app.Logger.LogError(error, "Vacancy database unavailable");
        await Results.Problem(statusCode: 503, title: "Хранилище вакансий временно недоступно.").ExecuteAsync(http);
    }
});
app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));
app.MapGet("/health/ready", async (IVacancyIngestionRepository repository, CancellationToken cancellation) =>
    await repository.IsReadyAsync(cancellation) ? Results.Ok(new { status = "ready" }) : Results.StatusCode(503));
app.MapGet("/vacancies/snapshots/latest", async (HttpContext http, string? direction,
    IVacancyIngestionRepository repository, CancellationToken cancellation) =>
{
    if (!VacancyManager.IsDirection(direction) || http.Request.Query.Any(pair => pair.Key != "direction" || pair.Value.Count != 1))
        return Results.Problem(statusCode: 400, title: "Укажите direction: analyst, csharp или qa.");
    var snapshot = await repository.LatestAsync(direction!, cancellation);
    return snapshot is null
        ? Results.Problem(statusCode: 503, title: "Завершённого среза для направления пока нет. Дождитесь окончания сбора и обработки вакансий.")
        : Results.Ok(snapshot);
}).Produces<SnapshotDocument>().ProducesProblem(400).ProducesProblem(503)
    .WithSummary("Последний полностью полученный срез для расчёта рекомендаций.");
app.MapGet("/vacancies/snapshots/history", async (HttpContext http, string? direction, int? limit,
    IVacancyIngestionRepository repository, CancellationToken cancellation) =>
{
    if (!VacancyManager.IsDirection(direction) || limit is < 1 or > 3 ||
        http.Request.Query.Any(pair => pair.Key is not ("direction" or "limit") || pair.Value.Count != 1))
        return Results.Problem(statusCode: 400, title: "Укажите direction: analyst, csharp или qa; limit: 1–3.");
    return Results.Ok(await repository.HistoryAsync(direction!, limit ?? 3, cancellation));
}).Produces<SnapshotDocument[]>().ProducesProblem(400).ProducesProblem(503)
    .WithSummary("До трёх последних завершённых срезов для публичной статистики и трендов.");
if (app.Environment.IsDevelopment())
{
    app.UseSwagger(options => options.RouteTemplate = "vacancies/openapi/{documentName}.json");
    app.UseSwaggerUI(options => { options.RoutePrefix = "vacancies/swagger"; options.SwaggerEndpoint("../openapi/v1.json", "Vacancy Service v1"); });
}
await app.RunAsync();
