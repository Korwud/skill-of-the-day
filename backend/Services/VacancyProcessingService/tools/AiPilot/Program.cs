using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Domain.Messages;
using VacancyProcessingService.Infrastructure.Clients;
using VacancyProcessingService.Infrastructure.Configurations;
using VacancyProcessingService.Infrastructure.Services;

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var builder = Host.CreateApplicationBuilder();
builder.Logging.ClearProviders(); // Never mix provider HTTP logs or vacancy text into reports.
builder.Services.AddAiSkillPilot(builder.Configuration);
var catalogUri = builder.Configuration["Skills:Address"] ?? "http://skill-service:8080/";
if (!Uri.TryCreate(catalogUri, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https") ||
    !string.IsNullOrEmpty(address.UserInfo) || !string.IsNullOrEmpty(address.Query) || !string.IsNullOrEmpty(address.Fragment))
{ Console.Error.WriteLine("Invalid Skills:Address."); return 2; }
builder.Services.AddHttpClient("skills", client => { client.BaseAddress = address; client.Timeout = TimeSpan.FromSeconds(5); client.MaxResponseContentBufferSize = 8_000_000; });
builder.Services.AddSingleton<ISkillCatalogSource>(provider => new HttpSkillCatalogSource(
    provider.GetRequiredService<IHttpClientFactory>(), TimeProvider.System, TimeSpan.FromMinutes(5)));
using var host = builder.Build();
var options = host.Services.GetRequiredService<AiSkillOptions>();

if (args is ["--status"])
{
    var receipts = Path.Combine(options.CacheDirectory, DateTime.UtcNow.ToString("yyyy-MM-dd"));
    Console.WriteLine(JsonSerializer.Serialize(new { model = AiSkillOptions.Model, enabledForNewCollections = options.Enabled,
        keyConfigured = !string.IsNullOrWhiteSpace(options.ApiKey), maxDailyCalls = options.MaxDailyCalls,
        attemptsToday = Directory.Exists(receipts) ? Directory.EnumerateFiles(receipts, "*.attempt").Count() : 0,
        reviews = Directory.Exists(options.CacheDirectory) ? Directory.EnumerateFiles(options.CacheDirectory, "*.json").Count() : 0 }, json));
    return 0;
}
if (args is ["--export"])
{
    if (Directory.Exists(options.CacheDirectory))
        foreach (var file in Directory.EnumerateFiles(options.CacheDirectory, "*.json").Order())
        {
            if (new FileInfo(file).Length > 131072) continue;
            var review = JsonSerializer.Deserialize<AiSkillReview>(await File.ReadAllTextAsync(file), json);
            if (review is not null) Console.WriteLine(JsonSerializer.Serialize(review, json));
        }
    return 0;
}
var run = args is ["--run"];
if (!run && args is not ["--dry-run"])
{
    Console.Error.WriteLine("Usage: AiPilot --status | --export | --dry-run < vacancies.jsonl | --run < vacancies.jsonl");
    return 2;
}
if (run)
{
    try { options.Validate(requireKey: true); }
    catch (InvalidOperationException failure) { Console.Error.WriteLine(failure.Message); return 2; }
}
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) => { eventArgs.Cancel = true; cancellation.Cancel(); };
var pilot = host.Services.GetRequiredService<AiSkillPilot>();
var statuses = new Dictionary<string, int>();
var processed = 0;
try
{
    var dictionary = run ? await host.Services.GetRequiredService<ISkillCatalogSource>().GetAsync(cancellation.Token) : null;
    string? line;
    while ((line = await Console.In.ReadLineAsync(cancellation.Token)) is not null)
    {
        if (processed >= 100) break; // A pilot is deliberately a small, bounded sample.
        if (string.IsNullOrWhiteSpace(line)) continue;
        if (line.Length > 300000) { Console.Error.WriteLine("Input row is too large."); return 2; }
        VacancyProcessedMessage? message;
        try { message = JsonSerializer.Deserialize<VacancyProcessedMessage>(line, json); }
        catch (JsonException) { Console.Error.WriteLine("Invalid input row JSON."); return 2; }
        if (message is null) { Console.Error.WriteLine("Invalid input row."); return 2; }
        processed++;
        string status;
        if (run)
        {
            var review = await pilot.ReviewAsync(message, dictionary!, cancellation.Token, explicitRun: true);
            status = review.Issue ?? review.Status;
            Console.WriteLine(JsonSerializer.Serialize(new { review.VacancyId, review.Status, review.Issue, count = review.Skills.Length }, json));
        }
        else status = message.Type == "vacancy" && message.Source == "hh.ru" && message.DirectionRelevant == true &&
            message.KeySkills is { Count: 0 } && message.Description is { Length: > 0 } &&
            message.Description.Length <= options.MaxDescriptionChars ? "eligible" : "skipped";
        statuses[status] = statuses.GetValueOrDefault(status) + 1;
    }
    Console.Error.WriteLine(JsonSerializer.Serialize(new { mode = run ? "pilot" : "dry-run", processed, statuses }, json));
    return statuses.Keys.Any(status => status is not ("candidates" or "no-skills" or "eligible" or "not-eligible" or "description-too-large" or "skipped")) ? 1 : 0;
}
catch (OperationCanceledException) { Console.Error.WriteLine("Pilot cancelled."); return 130; }
catch (SkillCatalogUnavailableException) { Console.Error.WriteLine("Skill catalogue unavailable; no AI request submitted."); return 1; }
