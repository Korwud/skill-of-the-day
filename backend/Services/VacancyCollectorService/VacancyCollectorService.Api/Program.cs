using Core.Observability;
using FluentMigrator.Runner;
using Microsoft.AspNetCore.Authentication;
using Microsoft.OpenApi;
using Npgsql;
using VacancyCollectorService.Api.Security;
using VacancyCollectorService.Infrastructure.Configurations;

if (args.Contains("--healthcheck"))
{
    try { using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        Environment.ExitCode = (await client.GetAsync("http://127.0.0.1:8080/health/ready")).IsSuccessStatusCode ? 0 : 1; }
    catch { Environment.ExitCode = 1; }
    return;
}
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceTelemetry("vacancy-collector-service");
builder.Services.AddCollectorInfrastructure(builder.Configuration);
builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options => {
    options.AddSecurityDefinition("bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT" });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("bearer", document)] = [] });
});
var address = builder.Configuration["Auth:Address"] ?? "http://auth-service:8080/";
if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
    !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
    throw new InvalidOperationException("Auth:Address must be an HTTP(S) URL.");
builder.Services.AddHttpClient("auth", client => { client.BaseAddress = new Uri(address.TrimEnd('/') + "/"); client.Timeout = TimeSpan.FromSeconds(4); });
builder.Services.AddAuthentication("Session").AddScheme<AuthenticationSchemeOptions, SessionAuthentication>("Session", _ => { });
builder.Services.AddAuthorizationBuilder().AddPolicy("Admin", policy => policy.RequireRole("Admin"));
var app = builder.Build();
if (args.Contains("--migrate") || builder.Configuration.GetValue("Collector:AutoMigrate", false))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<IMigrationRunner>().MigrateUp();
    if (args.Contains("--migrate")) return;
}
app.UseServiceRequestLogging();
app.UseExceptionHandler();
app.Use(async (http, next) => {
    http.Response.Headers.CacheControl = "no-store";
    try { await next(); }
    catch (NpgsqlException) { await Results.Problem(statusCode: 503, title: "История сборов временно недоступна.").ExecuteAsync(http); }
});
app.UseAuthentication(); app.UseAuthorization();
app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));
app.MapGet("/health/ready", async (NpgsqlDataSource database, CancellationToken cancellation) => {
    await using var connection = await database.OpenConnectionAsync(cancellation);
    await using var command = new NpgsqlCommand("SELECT to_regclass('collector.runs') IS NOT NULL", connection);
    return await command.ExecuteScalarAsync(cancellation) is true ? Results.Ok(new { status = "ready" }) : Results.StatusCode(503);
});
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
app.MapControllers();
await app.RunAsync();
