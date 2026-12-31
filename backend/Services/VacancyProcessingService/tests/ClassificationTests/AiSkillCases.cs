using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Application.Services;
using VacancyProcessingService.Domain.Classification;
using VacancyProcessingService.Domain.Messages;
using VacancyProcessingService.Infrastructure.Clients;
using VacancyProcessingService.Infrastructure.Configurations;
using VacancyProcessingService.Infrastructure.Services;

internal static class AiSkillCases
{
    public static async Task VerifyAsync(Action<bool, string> check)
    {
        var dictionary = new SkillDictionary(new(1, 7, [new("sql", "SQL", ["Structured Query Language"]), new("git", "Git", []), new("c", "C", []), new("csharp", "C#", [])]));
        const string text = "Требуется SQL. Желателен Git. Используем C#. SQL или Git — обсудим.";
        string Payload(string name = "SQL", string category = "required", string evidence = "Требуется SQL.") =>
            JsonSerializer.Serialize(new { skills = new[] { new { name, category, evidence } } });
        var parsed = AiSkillResponseValidator.Parse(Payload(), text, dictionary);
        check(parsed is { Status: "candidates", Skills.Length: 1 } && parsed.Skills[0].CanonicalCode == "sql", "AI exact evidence maps a canonical skill without creating it");
        check(AiSkillResponseValidator.Parse(Payload("Git", "desired", "Желателен Git."), text, dictionary).Skills[0].Category == "desired", "AI optional category remains optional");
        check(AiSkillResponseValidator.Parse(Payload("SQL", "ambiguous", "SQL или Git — обсудим."), text, dictionary).Skills[0].Category == "ambiguous", "AI alternatives retain an ambiguous category");
        foreach (var invalid in new[] { "not json", "{\"skills\":null}", "{\"skills\":[],\"extra\":true}",
            Payload("Docker"), Payload(evidence: "SQL обязателен"), Payload("C", evidence: "Используем C#."),
            Payload(category: "mandatory"), Payload("SQL\n"), "{\"skills\":[{\"name\":\"SQL\",\"name\":\"Git\",\"category\":\"required\",\"evidence\":\"Требуется SQL.\"}]}" })
            check(AiSkillResponseValidator.Parse(invalid, text, dictionary).Status == "invalid-response", "AI rejects malformed or unsupported evidence");
        check(AiSkillResponseValidator.Parse("{\"skills\":[]}", text, dictionary).Status == "no-skills", "AI empty answer cannot manufacture requirements");
        check(AiSkillResponseValidator.Parse(Payload("Kafka", evidence: "Нужна Kafka."), "Нужна Kafka.", dictionary).Skills[0].CanonicalCode is null, "AI unknown names stay candidates outside the catalogue");
        var duplicates = JsonSerializer.Serialize(new { skills = new[] { new { name = "SQL", category = "required", evidence = "SQL" }, new { name = "SQL", category = "desired", evidence = "SQL" } } });
        check(AiSkillResponseValidator.Parse(duplicates, text, dictionary).Issue == "duplicate-or-conflicting-skill", "AI duplicate or conflicting requirements are rejected");

        var folder = Path.Combine(Path.GetTempPath(), "skill-day-ai-tests-" + Guid.NewGuid().ToString("N"));
        var options = new AiSkillOptions { Enabled = true, ApiKey = "test-key", MaxDailyCalls = 1, CacheDirectory = folder };
        var clock = new TestClock();
        var handler = new FakeHandler();
        using var http = new HttpClient(handler);
        var adapter = new ZaiSkillExtractor(http, options);
        var pilot = new AiSkillPilot(adapter, options, clock, NullLogger<AiSkillPilot>.Instance);
        handler.Respond = async request =>
        {
            check(request.RequestUri!.ToString() == ZaiSkillExtractor.Endpoint && request.Headers.Authorization?.Scheme == "Bearer", "AI uses only the official HTTPS inference endpoint");
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            check(body.RootElement.GetProperty("model").GetString() == "glm-4.7-flash" &&
                body.RootElement.GetProperty("response_format").GetProperty("type").GetString() == "json_object" &&
                body.RootElement.GetProperty("thinking").GetProperty("type").GetString() == "disabled" &&
                !body.RootElement.TryGetProperty("tools", out _), "AI request is bounded JSON extraction with no tools or paid fallback");
            return Envelope(Payload());
        };
        VacancyProcessedMessage Message(string id = "pilot-test") => new()
        {
            Snapshot = Guid.NewGuid(), VacancyId = id, Direction = "analyst", DirectionRelevant = true,
            Title = "Системный аналитик", Description = text, KeySkills = [],
            Required = [], StructureRecognized = false, ClassifierVersion = "hh-key-skills-v1"
        };
        try
        {
            var message = Message();
            var original = JsonSerializer.Serialize(message);
            var first = await pilot.ReviewAsync(message, dictionary, default);
            check(first.Status == "candidates" && handler.Calls == 1, "AI pilot stores a successful shadow review");
            check(JsonSerializer.Serialize(message) == original, "AI pilot cannot change key_skills, recognized status, classifier or coverage inputs");
            var restarted = new AiSkillPilot(adapter, options, clock, NullLogger<AiSkillPilot>.Instance);
            var cached = await restarted.ReviewAsync(message, dictionary, default);
            check(cached.InputHash == first.InputHash && handler.Calls == 1, "AI cache survives service recreation without a second request");
            check((await pilot.ReviewAsync(Message("other"), dictionary, default)).Issue == "daily-budget-exhausted" && handler.Calls == 1, "AI persistent daily budget blocks excess requests");
            clock.Now = clock.Now.AddDays(1);
            check((await pilot.ReviewAsync(Message("other"), dictionary, default)).Status == "candidates" && handler.Calls == 2, "AI daily budget resets at the UTC date boundary");

            var tagged = Message(); tagged.KeySkills.Add("SQL");
            check((await pilot.ReviewAsync(tagged, dictionary, default)).Status == "skipped" && handler.Calls == 2, "AI never reparses populated HH key_skills");
            var irrelevant = Message(); irrelevant.DirectionRelevant = false;
            check((await pilot.ReviewAsync(irrelevant, dictionary, default)).Status == "skipped", "AI never admits an out-of-direction vacancy");
            var large = Message(); large.Description = new string('x', options.MaxDescriptionChars + 1);
            check((await pilot.ReviewAsync(large, dictionary, default)).Issue == "description-too-large", "AI oversized descriptions are skipped without truncating requirements");
            options.Enabled = false;
            check((await pilot.ReviewAsync(Message(), dictionary, default)).Status == "disabled", "AI is inert when disabled");
            options.Enabled = true;

            handler.Respond = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                { Content = new StringContent("do not leak provider error body or credentials") });
            clock.Now = clock.Now.AddDays(1);
            var limited = await pilot.ReviewAsync(Message("rate"), dictionary, default);
            check(limited.Issue == "provider-rate-limit" && limited.Skills.Length == 0, "AI rate limits produce a safe reason code and no invented skills");
            check((await restarted.ReviewAsync(Message("paused"), dictionary, default)).Issue == "provider-paused", "AI backoff persists across service instances");
            handler.Respond = _ => Task.FromResult(Envelope(Payload(), finish: "length"));
            check((await adapter.ExtractAsync("title", text, dictionary, default)).Status == "invalid-response", "AI truncated generations are rejected");
            handler.Respond = _ => Task.FromResult(Envelope(Payload(), model: "some-paid-model"));
            check((await adapter.ExtractAsync("title", text, dictionary, default)).Status == "invalid-response", "AI unexpected provider models are rejected");
            handler.Respond = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not json") });
            check((await adapter.ExtractAsync("title", text, dictionary, default)).Issue == "invalid-provider-envelope", "AI malformed provider envelopes are contained");
            handler.Respond = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('x', 65537)) });
            check((await adapter.ExtractAsync("title", text, dictionary, default)).Issue == "response-too-large", "AI response byte limit is enforced");
            handler.Respond = _ => throw new HttpRequestException("transport details must not escape");
            check((await adapter.ExtractAsync("title", text, dictionary, default)).Issue == "provider-connection", "AI transport failures return safe reason codes");
            handler.Respond = _ => throw new TaskCanceledException();
            check((await adapter.ExtractAsync("title", text, dictionary, default)).Issue == "provider-timeout", "AI timeout cannot stall canonical ingestion");

            var crashFolder = Path.Combine(folder, "crash");
            var crashOptions = new AiSkillOptions { Enabled = true, ApiKey = "test-key", CacheDirectory = crashFolder };
            using var cancel = new CancellationTokenSource();
            var crashing = new DelegateExtractor(() => { cancel.Cancel(); throw new OperationCanceledException(cancel.Token); });
            var interrupted = new AiSkillPilot(crashing, crashOptions, clock, NullLogger<AiSkillPilot>.Instance);
            var crashed = Message("crash");
            try { await interrupted.ReviewAsync(crashed, dictionary, cancel.Token); check(false, "AI cancellation must propagate"); }
            catch (OperationCanceledException) { check(true, "AI host cancellation propagates without acknowledging the vacancy"); }
            check((await interrupted.ReviewAsync(crashed, dictionary, default)).Issue == "attempt-already-recorded", "AI replay after an interrupted request cannot exceed its durable reservation");
            var parallelFolder = Path.Combine(folder, "parallel");
            var parallelOptions = new AiSkillOptions { Enabled = true, ApiKey = "test-key", CacheDirectory = parallelFolder };
            var counter = new DelegateExtractor(async () => { await Task.Delay(50); return parsed; });
            var parallel = new AiSkillPilot(counter, parallelOptions, clock, NullLogger<AiSkillPilot>.Instance);
            var concurrentMessage = Message("parallel");
            await Task.WhenAll(parallel.ReviewAsync(concurrentMessage, dictionary, default), parallel.ReviewAsync(concurrentMessage, dictionary, default));
            check(counter.Calls == 1, "AI concurrent pilot runners share one cache entry and reservation");
            var audit = string.Join('\n', Directory.EnumerateFiles(folder, "*.json").Select(File.ReadAllText));
            check(!audit.Contains("test-key") && !audit.Contains("do not leak"), "AI audit never stores API credentials or provider error bodies");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }

    private static HttpResponseMessage Envelope(string content, string finish = "stop", string model = "glm-4.7-flash") =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
        { model, choices = new[] { new { finish_reason = finish, message = new { content } } } }), Encoding.UTF8, "application/json") };
    private sealed class FakeHandler : HttpMessageHandler
    {
        public int Calls;
        public Func<HttpRequestMessage, Task<HttpResponseMessage>> Respond = _ => throw new InvalidOperationException();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        { Calls++; cancellation.ThrowIfCancellationRequested(); return Respond(request); }
    }
    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class DelegateExtractor(Func<Task<AiExtraction>> run) : IAiSkillExtractor
    {
        public int Calls;
        public Task<AiExtraction> ExtractAsync(string title, string description, SkillDictionary dictionary, CancellationToken cancellation)
        { Calls++; return run(); }
    }
}
