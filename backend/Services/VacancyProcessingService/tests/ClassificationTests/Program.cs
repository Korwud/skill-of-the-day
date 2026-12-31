using System.Net;
using System.Text.Json;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Application.Services;
using VacancyProcessingService.Domain.Classification;
using VacancyProcessingService.Domain.Messages;
using VacancyProcessingService.Infrastructure.Clients;

if (args.Length > 0)
{
    await CorpusReview.RunAsync(args);
    return;
}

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

LevelCases.Verify(Check);
DirectionCases.Verify(Check);
await AiSkillCases.VerifyAsync(Check);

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
Case("Common expectation heading with yo", "Ждём от тебя:\nЗнание SQL\nБудет плюсом — Git\nМы предлагаем:\nDocker", true,
    ["sql"], ["git"], ["docker"]);
Case("Heading without punctuation keeps inline content", "Требования Знание SQL и Git\nУсловия Удалённая работа", true,
    ["sql", "git"], [], []);
Case("Long introductory heading starts the requirements block", "Мы ожидаем, что с задачами справится кандидат с опытом:\nSQL\nGit", true,
    ["sql", "git"], [], []);
Case("A later mandatory section cannot disappear behind responsibilities", "Требования: SQL\nЗадачи: Git\nЧтобы справляться с задачами необходимо:\nOracle", false,
    ["sql"], [], ["git"], issue: "unresolved-required-text");
Case("Optional inline clause does not change the next bullet", "Требования:\nSQL, желательно Git\nDocker", true,
    ["sql", "docker"], ["git"], []);
Case("Explicit inline desired heading starts a section for following lines", "Требования: SQL. Будет плюсом: Git\nDocker", true,
    ["sql"], ["git", "docker"], []);
Case("Explicit inline required heading starts a section for following lines", "Будет плюсом: Git. Требования: SQL\nDocker", true,
    ["sql", "docker"], ["git"], []);
Case("Optional sentence scopes the rest of its line", "Требования:\nSQL\nПриветствуется опыт Git. Docker.\nJava", true,
    ["sql", "java"], ["git", "docker"], []);
Case("Unknown headings cannot inherit mandatory scope", "Требования: SQL\nОсобый раздел:\nGit", false,
    ["sql"], [], ["git"], issue: "unrecognized-heading");
Case("Unknown requirements heading cannot hide an incomplete block", "Наши особые требования:\nOracle\nGit обязателен", false,
    ["git"], [], [], issue: "unrecognized-heading");
Case("Introductory prefix cannot swallow an unknown required technology", "Мы ожидаем Oracle:\nGit обязателен", false,
    ["git"], [], [], issue: "unrecognized-heading");
Case("Unknown requirement headings mentioning known skills still block incomplete parsing", "Особые требования к SQL:\nOracle\nGit обязателен", false,
    ["git"], [], [], issue: "unrecognized-heading");
Case("Expectation heading without a colon cannot be skipped", "Git обязателен\nЧто ждём от кандидата\nОпыт работы с Oracle", false,
    ["git"], [], [], issue: "unresolved-required-text");
Case("Conditional work is not a mandatory skill", "Требования: Git\nОбязанности:\nSQL при необходимости", true,
    ["git"], [], ["sql"]);
Case("Education and tenure do not create skills", "Требования:\nВысшее техническое образование\nОпыт работы на аналогичной позиции от 3-х лет\nЗнание SQL", true,
    ["sql"], [], []);
Case("Education prefix does not hide an unknown specialization", "Требования:\nSQL\nВысшее образование в области электроники", false,
    ["sql"], [], [], issue: "unresolved-required-text");
Case("Experience clause does not hide an unknown technology", "Требования:\nSQL\nОпыт работы с Oracle от 3 лет", false,
    ["sql"], [], [], issue: "unresolved-required-text");
Case("Education-only requirements cannot turn tags into required skills", "Требования:\nВысшее техническое образование", false,
    [], [], ["sql"], ["SQL"], issue: "no-explicit-required-skills");
Case("Generic wrappers preserve mandatory technologies", "Наши ожидания:\nОпыт коммерческой разработки на C# от 1 года\nПонимание принципов ООП", false,
    ["csharp"], [], [], issue: "unresolved-required-text");

var itCatalog = JsonSerializer.Deserialize<ClassifierCatalog>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "catalog.it.json")),
    new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
var itDictionary = new SkillDictionary(itCatalog);
void ItCase(string name, string text, string[] required, string[] desired, string[]? tags = null)
{
    var result = RequirementClassifier.Classify(text, tags ?? [], itDictionary);
    Check(result.StructureRecognized && result.Required.Order().SequenceEqual(required.Order()) && result.Desired.Order().SequenceEqual(desired.Order()),
        name + " :: " + JsonSerializer.Serialize(result));
}
ItCase("Cyrillic spelling and qualified database aliases use canonical codes",
    "Нам важно\nЗнание платформы .Net, ООП, алгоритмов и структур данных.\nОпыт коммерческой разработки на С# от 1 года.\nРабота с ASP.NET Core.\nЗнание БД PostgreSQL.\nПриветствуется опыт работы с Kafka, gRPC, Redis и ClickHouse.",
    ["dotnet", "oop", "algorithms-data-structures", "csharp", "aspnet-core", "postgresql"], ["kafka", "grpc", "redis", "clickhouse"]);
ItCase("Coordinated testing names keep both mandatory skills",
    "Требования:\nОпыт работы в сфере функционального и интеграционного тестирования;\nОпыт работы со средствами автоматизации тестирования;\nЖелательно знание Python (скрипты и т. д.).\nУсловия:\nSQL",
    ["functional-testing", "integration-testing", "automated-testing"], ["python"]);
ItCase("Three coordinated testing names are expanded without losing a requirement",
    "Требования:\nОпыт функционального, регрессионного и интеграционного тестирования",
    ["functional-testing", "regression-testing", "integration-testing"], []);
ItCase("Analyst requirements include notation, tools and methodology",
    "Требования: Знание принципов проектирования REST API, умение писать спецификации и тестировать их (Postman, Swagger);\nЗнание нотаций UML, BPMN, EPC;\nОпыт работы по гибким методологиям;\nЗнание SQL на базовом уровне.\nБудет преимуществом:\ngRPC",
    ["rest-api", "postman", "swagger", "uml", "bpmn", "epc", "agile", "sql"], ["grpc"]);
Check(!RequirementClassifier.Classify("Требования: опыт функционального взаимодействия и SQL", [], itDictionary).StructureRecognized,
    "Testing expansion never invents skills for unrelated adjectives");
Check(!RequirementClassifier.Classify("Требования: PostgreSQL или Oracle", [], itDictionary).StructureRecognized,
    "A larger catalogue never converts alternatives into a conjunction");
Check(itDictionary.Resolve("С#") == "csharp" && itDictionary.Resolve("ТЕСТ-КЕЙСОВ") == "test-cases",
    "Curated aliases keep existing canonical skill codes");
GoldCases.Verify(itDictionary, Check);

var tagsOnly = KeySkillClassifier.Classify(["Structured Query Language", "sql", "Ｇｉｔ", " C# "], dictionary);
Check(tagsOnly.StructureRecognized && tagsOnly.Required.SequenceEqual(["csharp", "git", "sql"]) &&
    tagsOnly.Desired.Length == 0 && tagsOnly.Mentioned.Length == 0,
    "Key skills resolve whole aliases, Unicode and duplicates to the calculation set");
var incompleteTags = KeySkillClassifier.Classify(["SQL", "Oracle"], dictionary);
Check(!incompleteTags.StructureRecognized && incompleteTags.Required.SequenceEqual(["sql"]) &&
    incompleteTags.UnrecognizedTerms.SequenceEqual(["Oracle"]) && incompleteTags.Issues.Contains("unresolved-key-skills"),
    "An unknown key skill is retained and cannot silently inflate coverage");
Check(!KeySkillClassifier.Classify(null, dictionary).StructureRecognized &&
    KeySkillClassifier.Classify([], dictionary).Issues.Contains("no-key-skills"),
    "Missing and empty tag lists are not zero-deficit vacancies");
Check(!KeySkillClassifier.Classify(["JavaScript UI"], dictionary).StructureRecognized,
    "Whole structured tags cannot be partially matched as known skills");
foreach (var tag in new[] { "", " ", "SQL\nGit", new string('x', 256) })
    Check(KeySkillClassifier.Classify([tag], dictionary).Issues.Contains("invalid-key-skill"), "Malformed tags are rejected");
Check(!KeySkillClassifier.Classify(Enumerable.Repeat("SQL", 65), dictionary).StructureRecognized,
    "Overlong tag lists are rejected rather than silently truncated");
Check(!KeySkillClassifier.Classify(["SQL"], new SkillDictionary(new(1, 0, []))).StructureRecognized,
    "An empty dictionary never accepts a tag list");

void ReviewedTags(string name, string[] tags, string[] expected)
{
    var actual = KeySkillClassifier.Classify(tags, itDictionary);
    Check(actual.StructureRecognized && actual.Required.SequenceEqual(expected.Order(StringComparer.Ordinal)),
        name + " :: " + JsonSerializer.Serialize(actual));
}
ReviewedTags("Reviewed vendor names and spelling variants share existing canonical IDs",
    ["Atlassian Jira", "Atlassian Confluence", "Test case", "Моделирование бизнес процессов"],
    ["jira", "confluence", "test-cases", "business-processes"]);
ReviewedTags("JSON API, REST API and the JSON format are separate concepts",
    ["JSON API", "REST API", "JSON"], ["json-api", "rest-api", "json"]);
ReviewedTags("Android platform, testing and IDE are not collapsed into one skill",
    ["Android", "Тестирование Android", "Android Studio"], ["android", "android-testing", "android-studio"]);
ReviewedTags("SQL dialects retain distinct canonical skills",
    ["PL/SQL", "T-SQL", "SQL"], ["plsql", "tsql", "sql"]);
ReviewedTags("System analysis remains distinct from requirements analysis",
    ["Системный анализ", "Анализ требований"], ["system-analysis", "requirements-analysis"]);
ReviewedTags("The 1C family, Enterprise platform, version 8 and ERP product retain separate skills",
    ["1С", "1С: Предприятие", "1С: Предприятие 8", "1C: ERP"],
    ["onec", "onec-enterprise", "onec-enterprise8", "onec-erp"]);
var deferredTags = KeySkillClassifier.Classify(["Контроль качества", "C/C++", "IT"], itDictionary);
Check(!deferredTags.StructureRecognized && deferredTags.Required.Length == 0 && deferredTags.UnrecognizedTerms.Length == 3,
    "Industrial quality control, generic IT and composite tags are not guessed as software skills");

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
var previouslyUnknown = new VacancyProcessedMessage { Description = "Неструктурированный текст", KeySkills = ["Oracle"] };
await reclassification.ApplyAsync(previouslyUnknown, CancellationToken.None);
Check(!previouslyUnknown.StructureRecognized, "Unknown key skills are unresolved before catalogue import");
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
    DetailsJson = """{"description":"<script>Требования: Java</script><!-- Требования: C --><h3>Требования</h3><ul><li>Знание SQL</li></ul><h3>Будет плюсом</h3><li>Git</li>","key_skills":[{"name":"SQL"},{"name":"Git"}]}"""
});
await classification.ApplyAsync(message, CancellationToken.None);
Check(message.StructureRecognized && message.Required.SequenceEqual(["git", "sql"]) && message.Desired.Length == 0 &&
    message.CatalogVersion == 8 && message.ClassifierVersion == KeySkillClassifier.Version,
    "Real parser uses HH tags, not required/optional wording in the description");
message.Description = null;
message.ClassificationIssues = ["html-cleaning-timeout"];
await classification.ApplyAsync(message, CancellationToken.None);
Check(message.StructureRecognized && message.ClassificationIssues.Length == 0,
    "Missing descriptions and HTML failures do not block a complete tag list");
message.KeySkills = [];
message.Description = "Требования: SQL";
await classification.ApplyAsync(message, CancellationToken.None);
Check(!message.StructureRecognized && message.Required.Length == 0,
    "The production path never falls back to text when tags are empty");
message = parser.Process(new VacancyRawMessage
{
    Snapshot = Guid.NewGuid(), Direction = "analyst", CollectedAt = DateTime.UtcNow, VacancyId = "124",
    VacancyJson = """{"id":"124","name":"Аналитик"}""",
    DetailsJson = JsonSerializer.Serialize(new { description = new string('x', 256001), key_skills = Array.Empty<object>() })
});
await classification.ApplyAsync(message, CancellationToken.None);
Check(!message.StructureRecognized && message.ClassificationIssues.Contains("no-key-skills"), "Oversized descriptions cannot manufacture a calculation set without tags");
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
