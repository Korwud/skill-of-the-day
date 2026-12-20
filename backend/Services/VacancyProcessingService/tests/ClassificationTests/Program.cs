using System.Net;
using System.Text.Json;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Application.Services;
using VacancyProcessingService.Domain.Classification;
using VacancyProcessingService.Domain.Messages;
using VacancyProcessingService.Infrastructure.Clients;

var skills = new ClassifierSkill[]
{
    new("sql", "SQL", ["Structured Query Language"]), new("git", "Git", []),
    new("docker", "Docker", []), new("dotnet", ".NET", []), new("sql-server", "SQL Server", []),
    new("java", "Java", []), new("javascript", "JavaScript", []),
    new("c", "C", []), new("csharp", "C#", []), new("cpp", "C++", []), new("plsql", "PL/SQL", [])
};
var catalog = new ClassifierCatalog(1, 7, skills);
var dictionary = new SkillDictionary(catalog);
var passed = 0;
void Check(bool valid, string message)
{
    if (!valid) throw new Exception(message);
    passed++; Console.WriteLine("PASS " + message);
}
void Case(string name, string? text, bool recognized, string[] required, string[] desired, string[] mentioned,
    string[]? tags = null, string? issue = null)
{
    var actual = RequirementClassifier.Classify(text, tags ?? [], dictionary);
    bool Same(string[] one, string[] two) => one.Order().SequenceEqual(two.Order());
    Check(actual.StructureRecognized == recognized && Same(actual.Required, required) && Same(actual.Desired, desired) &&
        Same(actual.Mentioned, mentioned) && (issue is null || actual.Issues.Contains(issue)),
        name + " :: " + JsonSerializer.Serialize(actual));
}

Case("Russian sections and category precedence", "Требования:\nУверенное знание SQL и работа с Git\nБудет плюсом:\nDocker\nНаш стек:\n.NET", true,
    ["sql", "git"], ["docker"], ["dotnet"], ["SQL", "Docker"]);
Case("English sections", "Requirements:\nStrong knowledge of SQL and Git\nNice to have:\nDocker\nBenefits:\n.NET", true,
    ["sql", "git"], ["docker"], ["dotnet"]);
Case("Aliases and Unicode normalize to stable codes", "Требования:\nЗнание Structured Query Language и Ｇｉｔ", true, ["sql", "git"], [], []);
Case("Comma separated optional clause", "Требования: SQL, желательно Git", true, ["sql"], ["git"], []);
Case("Standalone explicit mandatory cue", "SQL обязателен", true, ["sql"], [], []);
Case("Alternatives are not a mandatory conjunction", "Требования: SQL или Git", false, ["sql", "git"], [], [], issue: "alternative-requirements");
Case("Slash between separate skills is ambiguous", "Требования: SQL / Git", false, ["sql", "git"], [], [], issue: "alternative-requirements");
Case("Slash inside a registered alias is literal", "Требования: PL/SQL", true, ["plsql"], [], []);
Case("Unknown mandatory technology blocks recognized status", "Требования: SQL и Oracle", false, ["sql"], [], [], issue: "unresolved-required-text");
Case("Unknown required line cannot silently disappear", "Требования:\nSQL\nОпыт работы с Oracle", false, ["sql"], [], [], issue: "unresolved-required-text");
Case("Explicitly optional skill stays a mention", "Требования:\nЗнание Git\nSQL не обязателен", true, ["git"], [], ["sql"]);
Case("Conflicting requirements block classification", "Требования:\nSQL\nSQL не обязателен", false, ["sql"], [], [], issue: "conflicting-requirements");
Case("Unsupported negation is not guessed", "Требования: без опыта SQL", false, ["sql"], [], [], issue: "ambiguous-negation");
Case("Only unclassified tags never imply requirements", null, false, [], [], ["sql", "git"], ["SQL", "Git", "Oracle"]);
Case("Desired-only descriptions do not manufacture a zero-deficit vacancy", "Будет плюсом: SQL и Git", false, [], ["sql", "git"], []);
Case("Responsibilities alone stay mentions", "Обязанности:\nРабота с SQL", false, [], [], ["sql"]);
Case("Longest alias wins", "Требования: SQL Server", true, ["sql-server"], [], []);
Case("Java is not extracted from JavaScript; Git is not extracted from GitHub", "Требования: JavaScript\nНаш стек: GitHub", true, ["javascript"], [], []);
Case("C, C# and C++ are distinct", "Требования: C# и C++", true, ["csharp", "cpp"], [], []);
Case("Framework punctuation and numbered bullets", "Требования:\n1. .NET\n2. C#", true, ["dotnet", "csharp"], [], []);
Case("Experience duration has no skill token", "Требования: Опыт работы с SQL не менее 2 лет", true, ["sql"], [], []);
Case("Unsupported version qualifiers are not silently dropped", "Требования: .NET 8", false, ["dotnet"], [], [], issue: "unresolved-required-text");
Case("Unparsed prose within requirements remains unresolved", "Требования: SQL в продакшене", false, ["sql"], [], [], issue: "unresolved-required-text");
Case("Duplicate appearances have one category", "Требования: SQL и SQL\nБудет плюсом: SQL и Git\nНаш стек: Git", true, ["sql"], ["git"], []);
Case("Unknown tags do not become mandatory without textual evidence", "Требования: SQL", true, ["sql"], [], [], ["Oracle"]);
Case("Overlarge text is preserved as an unresolved case", new string('x', 128001), false, [], [], [], issue: "description-too-large");
Case("Multiple headings in one paragraph keep their scope", "Требования: SQL. Будет плюсом: Git. Требования: Docker", true,
    ["sql", "docker"], ["git"], []);
Case("Mixed mandatory and optional clauses cannot downgrade a required skill", "Требования:\nSQL\nGit обязателен, Docker желателен", false,
    ["sql"], ["git", "docker"], [], issue: "mixed-requirement-cues");
Case("Ambiguous optional modifier cannot downgrade a whole skill list", "Требования:\nSQL\nGit, Docker желателен", false,
    ["sql"], ["git", "docker"], [], issue: "ambiguous-optional-scope");
Case("Negation of one skill cannot silently negate another", "Требования:\nSQL\nGit не обязателен, Docker", false,
    ["sql"], [], ["git", "docker"], issue: "ambiguous-negation");
Case("Required cue after a desired heading remains mandatory", "Требования: SQL\nБудет плюсом: Git\nDocker требуется", true,
    ["sql", "docker"], ["git"], []);

foreach (var invalid in new[]
{
    catalog with { SchemaVersion = 2 }, catalog with { Skills = null! },
    catalog with { Skills = [skills[0], skills[0]] },
    catalog with { Skills = [skills[0], new("other", "Other", ["sql"])] },
    catalog with { Skills = [skills[0] with { Synonyms = null! }] }
})
{
    try { _ = new SkillDictionary(invalid); throw new Exception("Invalid catalogue accepted"); }
    catch (InvalidDataException) { Check(true, "Invalid or ambiguous catalogue is rejected"); }
}

var handler = new CatalogHandler(catalog);
var clock = new TestClock();
var source = new HttpSkillCatalogSource(new TestClientFactory(handler), clock, TimeSpan.FromSeconds(60));
var lookups = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => source.GetAsync(CancellationToken.None)));
Check(handler.Requests == 1 && lookups.All(item => item.Version == 7), "Parallel classification shares one cached catalogue request");
var reclassification = new VacancyClassification(source);
var previouslyUnknown = new VacancyProcessedMessage { Description = "Требования: Oracle" };
await reclassification.ApplyAsync(previouslyUnknown, CancellationToken.None);
Check(!previouslyUnknown.StructureRecognized, "Unknown required skills are unresolved before catalogue import");
handler.Document = catalog with { Version = 8, Skills = [.. skills, new("oracle", "Oracle", [])] };
clock.Advance(TimeSpan.FromSeconds(61));
Check((await source.GetAsync(CancellationToken.None)).Resolve("Oracle") == "oracle", "Imported skills become visible after cache expiry");
await reclassification.ApplyAsync(previouslyUnknown, CancellationToken.None);
Check(previouslyUnknown.StructureRecognized && previouslyUnknown.Required.SequenceEqual(["oracle"]) && previouslyUnknown.CatalogVersion == 8,
    "Explicit reclassification can resolve a previous failure after catalogue import");
clock.Advance(TimeSpan.FromSeconds(61)); handler.Status = HttpStatusCode.ServiceUnavailable;
try { await source.GetAsync(CancellationToken.None); throw new Exception("Stale catalogue used after upstream failure"); }
catch (SkillCatalogUnavailableException) { Check(true, "Unavailable catalogue is not replaced by stale data"); }
handler.Status = HttpStatusCode.OK; handler.Raw = "{invalid";
try { await source.GetAsync(CancellationToken.None); throw new Exception("Malformed JSON accepted"); }
catch (SkillCatalogUnavailableException) { Check(true, "Malformed catalogue is a dependency failure, not a bad vacancy"); }
handler.Raw = null;
using (var cancelled = new CancellationTokenSource())
{
    cancelled.Cancel();
    try { await source.GetAsync(cancelled.Token); throw new Exception("Cancellation ignored"); }
    catch (OperationCanceledException) { Check(true, "Caller cancellation is preserved"); }
}

var classification = new VacancyClassification(source);
var marker = new VacancyProcessedMessage { Type = "snapshot-completed" };
var priorRequests = handler.Requests; handler.Status = HttpStatusCode.ServiceUnavailable;
await classification.ApplyAsync(marker, CancellationToken.None);
Check(handler.Requests == priorRequests && marker.CatalogVersion is null, "Completion markers do not depend on the catalogue");
handler.Status = HttpStatusCode.OK;
var parser = new VacancyProcessor();
var message = parser.Process(new VacancyRawMessage
{
    Snapshot = Guid.NewGuid(), Direction = "analyst", CollectedAt = DateTime.UtcNow, VacancyId = "123",
    VacancyJson = """{"id":"123","name":"Аналитик","work_format":null}""",
    DetailsJson = """{"description":"<script>Требования: Java</script><!-- Требования: C --><h3>Требования</h3><ul><li>Знание SQL</li></ul><h3>Будет плюсом</h3><li>Git</li>","key_skills":null}"""
});
await classification.ApplyAsync(message, CancellationToken.None);
Check(message.StructureRecognized && message.Required.SequenceEqual(["sql"]) && message.Desired.SequenceEqual(["git"]) &&
    message.CatalogVersion == 8 && message.ClassifierVersion == "rules-v1", "Real parser and classifier handle HTML, null source lists and metadata");
message = parser.Process(new VacancyRawMessage
{
    Snapshot = Guid.NewGuid(), Direction = "analyst", CollectedAt = DateTime.UtcNow, VacancyId = "124",
    VacancyJson = """{"id":"124","name":"Аналитик"}""",
    DetailsJson = JsonSerializer.Serialize(new { description = new string('x', 256001), key_skills = Array.Empty<object>() })
});
await classification.ApplyAsync(message, CancellationToken.None);
Check(!message.StructureRecognized && message.ClassificationIssues.Contains("html-too-large"), "Skipped HTML parsing never produces a recognized partial result");
Check(handler.Paths.All(path => path == "/skills/catalog") && !handler.SawAuthorization,
    "Catalogue calls use only its public endpoint, without user credentials");
Console.WriteLine($"RESULT {passed} checks passed");

sealed class TestClock : TimeProvider
{
    private DateTimeOffset now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(TimeSpan value) => now += value;
}
sealed class CatalogHandler(ClassifierCatalog document) : HttpMessageHandler
{
    public ClassifierCatalog Document { get; set; } = document;
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public string? Raw { get; set; }
    public int Requests { get; private set; }
    public bool SawAuthorization { get; private set; }
    public List<string> Paths { get; } = [];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        Requests++; Paths.Add(request.RequestUri!.AbsolutePath); SawAuthorization |= request.Headers.Authorization is not null;
        return Task.FromResult(new HttpResponseMessage(Status)
        { Content = new StringContent(Raw ?? JsonSerializer.Serialize(Document, new JsonSerializerOptions(JsonSerializerDefaults.Web)), System.Text.Encoding.UTF8, "application/json") });
    }
}
sealed class TestClientFactory(HttpMessageHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { BaseAddress = new Uri("http://skill-service/") };
}
