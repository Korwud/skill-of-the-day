using System.Security.Claims;
using FluentMigrator.Runner;
using Microsoft.AspNetCore.Authentication;
using Microsoft.OpenApi;
using Npgsql;
using Core.Observability;
using SkillService.Api.Security;
using SkillService.Application;
using SkillService.Domain;
using SkillService.Infrastructure.Configurations;

if (args.Contains("--healthcheck"))
{
    try
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };

        Environment.ExitCode = (await client.GetAsync("http://127.0.0.1:8080/health/ready")).IsSuccessStatusCode ? 0 : 1;
    }
    catch
    {
        Environment.ExitCode = 1;
    }

    return;
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSkillInfrastructure(builder.Configuration);

builder.WebHost.ConfigureKestrel(server =>
    server.Limits.MaxRequestBodySize = 1_100_000);

builder.AddServiceTelemetry("skill-service");

var authAddress = builder.Configuration["Auth:Address"] ?? "http://auth-service:8080/";

if (!Uri.TryCreate(authAddress, UriKind.Absolute, out var authUri)
    || authUri.Scheme is not ("http" or "https")
    || !string.IsNullOrEmpty(authUri.UserInfo))
{
    throw new InvalidOperationException("Auth:Address must be an HTTP(S) URL without credentials.");
}

builder.Services.AddHttpClient("auth", client =>
{
    client.BaseAddress = authUri;
    client.Timeout = TimeSpan.FromSeconds(4);
});

builder.Services
    .AddAuthentication("Session")
    .AddScheme<AuthenticationSchemeOptions, SessionAuthentication>("Session", _ => { });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Admin", policy => policy.RequireRole("Admin"));

builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Навык дня — Skill Service",
        Version = "v1"
    });

    options.AddServer(new OpenApiServer
    {
        Url = "/api"
    });

    options.AddSecurityDefinition("bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });

    options.DocInclusionPredicate((_, description) =>
        description.RelativePath?.StartsWith("skills/") == true);

    options.DocumentFilter<AdminSecurity>();
});

var app = builder.Build();

app.UseServiceRequestLogging();

app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = error => error is BadHttpRequestException bad ? bad.StatusCode : 500
});

app.Use(async (http, next) =>
{
    http.Response.Headers.CacheControl = "no-store";

    try
    {
        await next();
    }
    catch (CatalogValidationException error)
    {
        await Results.ValidationProblem(error.Errors, title: "Проверьте данные справочника.")
            .ExecuteAsync(http);
    }
    catch (UnrecognizedTermNotFoundException error)
    {
        await Results.Problem(statusCode: 404, title: error.Message).ExecuteAsync(http);
    }
    catch (CatalogConflictException error)
    {
        await Results.Problem(statusCode: 409, title: error.Message)
            .ExecuteAsync(http);
    }
    catch (NpgsqlException error)
    {
        app.Logger.LogError(error, "Skill database unavailable");
        await Results.Problem(statusCode: 503, title: "Хранилище навыков временно недоступно.").ExecuteAsync(http);
    }
});

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));

app.MapGet("/health/ready", async (NpgsqlDataSource db, CancellationToken cancellation) =>
{
    try
    {
        await using var conn = await db.OpenConnectionAsync(cancellation);

        await using var command = new NpgsqlCommand("""
            SELECT EXISTS(SELECT 1 FROM skill.catalog_state WHERE id=1)
              AND to_regclass('skill.vacancy_ingestions') IS NOT NULL
              AND to_regclass('skill.unrecognized_occurrences') IS NOT NULL
              AND to_regclass('skill.unrecognized_reviews') IS NOT NULL
              AND to_regclass('skill.automatic_skill_sources') IS NOT NULL
            """, conn);
        return await command.ExecuteScalarAsync(cancellation) is true
            ? Results.Ok(new { status = "ready" }) : Results.StatusCode(503);
    }
    catch (NpgsqlException)
    {
        return Results.StatusCode(503);
    }
});

var skills = app.MapGroup("/skills")
    .WithTags("Skills");

// Only service-to-service traffic on the private network. Gateway routes /skills, not /internal.
app.MapPost("/internal/skills/vacancies/resolve", async (VacancySkillKey key,
    IVacancySkillsRepository repository, CancellationToken cancellation) =>
{
    try { key.Validate(); }
    catch (ArgumentException) { return Results.Problem(statusCode: 400, title: "Некорректный ключ вакансии."); }
    var resolution = await repository.ResolveAsync(key, cancellation);
    return resolution is null
        ? Results.Problem(statusCode: 409, title: "Навыки этой вакансии ещё обрабатываются.")
        : Results.Ok(resolution);
}).Produces<VacancySkillResolution>().ProducesProblem(400).ProducesProblem(409).ProducesProblem(503);

skills.MapGet("/catalog", async (ICatalogRepository repository, CancellationToken cancellation) =>
        Results.Ok(await repository.GetAsync(cancellation)))
    .WithSummary("Справочник навыков, синонимов и базовых навыков по направлениям.");

var admin = skills.MapGroup("/admin")
    .RequireAuthorization("Admin");

admin.MapGet("/unrecognized", async (HttpRequest request, string? query, string? status, string? direction,
    int? page, int? pageSize, IUnrecognizedTermsRepository repository, CancellationToken cancellation) =>
{
    var allowed = new[] { "query", "status", "direction", "page", "pageSize" };
    if (request.Query.Any(item => item.Value.Count != 1 || !allowed.Contains(item.Key)))
        return Results.Problem(statusCode: 400, title: "Передайте только поддерживаемые фильтры без повторов.");
    return Results.Ok(await repository.ListAsync(new(query ?? "", status ?? "pending", direction ?? "all",
        page ?? 1, pageSize ?? 25), cancellation));
}).Produces<UnrecognizedPage>().WithSummary("Накопитель: уникальные вакансии, статусы и поиск, по убыванию числа встреч.");

admin.MapPost("/unrecognized/{id:long}/link", async (long id, LinkTermRequest request, ClaimsPrincipal user,
    IUnrecognizedTermsRepository repository, CancellationToken cancellation) =>
    Results.Ok(await repository.LinkAsync(id, request, Guid.Parse(user.FindFirstValue("sub")!), cancellation)))
    .Produces<TermReviewResult>().WithSummary("Связать термин с навыком: атомарно добавить синоним и сохранить решение администратора.");

admin.MapPost("/unrecognized/{id:long}/create", async (long id, CreateTermRequest request, ClaimsPrincipal user,
    IUnrecognizedTermsRepository repository, CancellationToken cancellation) =>
    Results.Ok(await repository.CreateAsync(id, request, Guid.Parse(user.FindFirstValue("sub")!), cancellation)))
    .Produces<TermReviewResult>().WithSummary("Создать канонический навык из записи накопителя, сохранив исходное написание.");

admin.MapPost("/unrecognized/{id:long}/reject", async (long id, RejectTermRequest request, ClaimsPrincipal user,
    IUnrecognizedTermsRepository repository, CancellationToken cancellation) =>
    Results.Ok(await repository.RejectAsync(id, request, Guid.Parse(user.FindFirstValue("sub")!), cancellation)))
    .Produces<TermReviewResult>().WithSummary("Отклонить термин без изменения справочника; решение сохраняется при новых встречах.");

admin.MapGet("/template", () =>
    Results.Json(CatalogImport.Example()))
    .WithSummary("Пример JSON: стартовый демонстрационный справочник, не утверждённая таксономия.");

admin.MapGet("/export", async (ICatalogRepository repository, CancellationToken cancellation) =>
{
    var catalog = await repository.GetAsync(cancellation);

    return Results.Json(new CatalogDocument(1, catalog.Skills));
})
    .WithSummary("Выгрузить текущий справочник в формате импорта.");

admin.MapPost("/import/preview", async (CatalogDocument document, ICatalogRepository repository, CancellationToken cancellation) =>
        Results.Ok(await repository.ImportAsync(document, null, null, true, cancellation)))
    .WithSummary("Проверить JSON и конфликты без изменения БД. Возвращает версию для импорта.");

admin.MapPost("/import", async (ImportRequest request, ClaimsPrincipal user, ICatalogRepository repository, CancellationToken cancellation) =>
{
    if (request.Version < 0)
    {
        return Results.ValidationProblem(
            new Dictionary<string, string[]>
            {
                ["version"] = ["Некорректная версия справочника."]
            });
    }

    return Results.Ok(await repository.ImportAsync(
        request.Catalog,
        request.Version,
        Guid.Parse(user.FindFirstValue("sub")!),
        false,
        cancellation));
}).WithSummary("Атомарно добавить/обновить записи после проверки версии. Отсутствующие записи сохраняются.");

if (app.Environment.IsDevelopment())
{
    app.UseSwagger(options => options.RouteTemplate = "skills/openapi/{documentName}.json");

    app.UseSwaggerUI(options =>
    {
        options.RoutePrefix = "skills/swagger";
        options.SwaggerEndpoint("../openapi/v1.json", "Skill Service v1");
        options.ConfigObject.PersistAuthorization = false;
    });
}

if (builder.Configuration.GetValue<bool>("Skill:AutoMigrate") || args.Contains("--migrate"))
{
    using var scope = app.Services.CreateScope();

    scope.ServiceProvider
        .GetRequiredService<IMigrationRunner>()
        .MigrateUp();
}

if (builder.Configuration.GetValue<bool>("Skill:SeedDemoCatalog"))
{
    using var scope = app.Services.CreateScope();

    await scope.ServiceProvider
        .GetRequiredService<ICatalogRepository>()
        .SeedIfEmptyAsync(CancellationToken.None);
}

if (!args.Contains("--migrate"))
{
    await app.RunAsync();
}

public sealed class AdminSecurity
    : Swashbuckle.AspNetCore.SwaggerGen.IDocumentFilter
{
    public void Apply(OpenApiDocument document, Swashbuckle.AspNetCore.SwaggerGen.DocumentFilterContext context)
    {
        foreach (var path in document.Paths
            .Where(path => path.Key.StartsWith("/skills/admin/")))
        {
            foreach (var operation in path.Value.Operations!.Values)
            {
                operation.Security =
                [
                    new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference("bearer", document)] = []
                    }
                ];
            }
        }
    }
}

public partial class Program;
