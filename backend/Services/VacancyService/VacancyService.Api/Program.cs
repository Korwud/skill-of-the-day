using FluentMigrator.Runner;
using Microsoft.OpenApi;
using Npgsql;
using Core.Observability;
using VacancyService.Application.Interfaces;
using VacancyService.Application.Services;
using VacancyService.Domain.Models;
using VacancyService.Infrastructure.Configurations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using VacancyService.Api.Security;
using VacancyService.Infrastructure.Repositories;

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
builder.WebHost.ConfigureKestrel(server => server.Limits.MaxRequestBodySize = 32768);
var authAddress = builder.Configuration["Auth:Address"] ?? "http://auth-service:8080/";
if (!Uri.TryCreate(authAddress, UriKind.Absolute, out var authUri) || authUri.Scheme is not ("http" or "https") ||
    !string.IsNullOrEmpty(authUri.UserInfo) || !string.IsNullOrEmpty(authUri.Query) || !string.IsNullOrEmpty(authUri.Fragment))
    throw new InvalidOperationException("Auth:Address must be an HTTP(S) URL without credentials, query or fragment.");
builder.Services.AddHttpClient("auth", client => { client.BaseAddress = new Uri(authAddress.TrimEnd('/') + "/"); client.Timeout = TimeSpan.FromSeconds(4); });
builder.Services.AddAuthentication("Session").AddScheme<AuthenticationSchemeOptions, SessionAuthentication>("Session", _ => { });
builder.Services.AddAuthorizationBuilder().AddPolicy("Admin", policy => policy.RequireRole("Admin"));
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "Навык дня — Vacancy Service", Version = "v1" });
    options.AddServer(new OpenApiServer { Url = "/api" });
    options.AddSecurityDefinition("bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT" });
    options.DocumentFilter<AdminSecurity>();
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
    catch (VacancyReviewNotFoundException error) { await Results.Problem(statusCode: 404, title: error.Message).ExecuteAsync(http); }
    catch (VacancyReviewConflictException error) { await Results.Problem(statusCode: 409, title: error.Message).ExecuteAsync(http); }
    catch (NpgsqlException error)
    {
        app.Logger.LogError(error, "Vacancy database unavailable");
        await Results.Problem(statusCode: 503, title: "Хранилище вакансий временно недоступно.").ExecuteAsync(http);
    }
});
app.UseAuthentication();
app.UseAuthorization();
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
// Internal, read-only status for the collector. Gateway does not expose snapshots.
app.MapGet("/vacancies/snapshots/progress", async (HttpRequest request, Guid? snapshotId,
    CollectionProgressRepository repository, CancellationToken cancellation) =>
    request.Query.Any(pair => pair.Key != "snapshotId" || pair.Value.Count != 1) || snapshotId == Guid.Empty
        ? Results.Problem(statusCode: 400, title: "Проверьте ID сбора.")
        : Results.Ok(await repository.GetAsync(snapshotId, cancellation)));
var reviews = app.MapGroup("/vacancies/admin/reviews").WithTags("Vacancy review").RequireAuthorization("Admin");
reviews.MapGet("", async (HttpRequest request, string? query, string? direction, string? status, int? page, int? pageSize,
    IVacancyReviewRepository repository, CancellationToken cancellation) =>
{
    var filters = new VacancyReviewQuery(query ?? "", direction ?? "all", status ?? "all", page ?? 1, pageSize ?? 25);
    var allowed = new[] { "query", "direction", "status", "page", "pageSize" };
    if (!filters.IsValid || request.Query.Any(item => item.Value.Count != 1 || !allowed.Contains(item.Key)))
        return Results.Problem(statusCode: 400, title: "Проверьте фильтры вакансий: направление, статус и страницу.");
    return Results.Ok(await repository.ListAsync(filters, cancellation));
}).Produces<VacancyReviewPage>().WithSummary("Вакансии последних завершённых сборов и сохранённые ручные пометки.");
reviews.MapPut("/{id}", async (string id, SaveVacancyReviewRequest request, ClaimsPrincipal user,
    IVacancyReviewRepository repository, CancellationToken cancellation) =>
{
    if (!request.IsValid || string.IsNullOrWhiteSpace(id) || id.Length > 255 || id.Any(char.IsControl))
        return Results.Problem(statusCode: 400, title: "Передайте обе пометки и актуальную revision вакансии.");
    return Results.Ok(await repository.SaveAsync(id, request, Guid.Parse(user.FindFirstValue("sub")!), cancellation));
}).Produces<VacancyReviewState>().WithSummary("Сохранить обе пометки с проверкой версии; они действуют во всех срезах этой вакансии.");
if (app.Environment.IsDevelopment())
{
    app.UseSwagger(options => options.RouteTemplate = "vacancies/openapi/{documentName}.json");
    app.UseSwaggerUI(options => { options.RoutePrefix = "vacancies/swagger"; options.SwaggerEndpoint("../openapi/v1.json", "Vacancy Service v1"); options.ConfigObject.PersistAuthorization = false; });
}
await app.RunAsync();

public sealed class AdminSecurity : Swashbuckle.AspNetCore.SwaggerGen.IDocumentFilter
{
    public void Apply(OpenApiDocument document, Swashbuckle.AspNetCore.SwaggerGen.DocumentFilterContext context)
    {
        foreach (var path in document.Paths.Where(path => path.Key.StartsWith("/vacancies/admin/")))
            foreach (var operation in path.Value.Operations!.Values)
                operation.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("bearer", document)] = [] }];
    }
}
