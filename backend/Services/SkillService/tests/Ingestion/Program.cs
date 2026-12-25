using System.Net;
using System.Net.Http.Json;
using Dapper;
using FluentMigrator.Runner;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SkillService.Application;
using SkillService.Domain;
using SkillService.Infrastructure;
using SkillService.Infrastructure.Configurations;
using VacancyService.Application.Interfaces;
using VacancyService.Infrastructure.Clients;

var connection = Environment.GetEnvironmentVariable("VACANCY_TEST_CONNECTION")
    ?? throw new InvalidOperationException("VACANCY_TEST_CONNECTION is required.");
if (!new NpgsqlConnectionStringBuilder(connection).Database!.StartsWith("skill_day_vacancy_test_"))
    throw new InvalidOperationException("Use an isolated test database.");
var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
{
    ["ConnectionStrings:SkillDb"] = connection, ["Kafka:Enabled"] = "false"
}).Build();
await using var provider = new ServiceCollection().AddSkillInfrastructure(configuration).BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();
var runner = scope.ServiceProvider.GetRequiredService<IMigrationRunner>();
runner.MigrateUp(); runner.MigrateUp();
await using var database = NpgsqlDataSource.Create(connection);
await using var sql = await database.OpenConnectionAsync();
var catalog = new CatalogRepository(database);
var repository = new VacancySkillsRepository(database);
var cancellation = CancellationToken.None;
var passed = 0;
void Check(bool valid, string message) { if (!valid) throw new Exception(message); passed++; Console.WriteLine("PASS " + message); }
async Task Reject<T>(Func<Task> action, string message) where T : Exception
{
    try { await action(); } catch (T) { Check(true, message); return; }
    throw new Exception("Expected " + typeof(T).Name + ": " + message);
}
await catalog.SeedIfEmptyAsync(cancellation);
var initial = await catalog.GetAsync(cancellation);
var sqlDefinition = initial.Skills.Single(skill => skill.Code == "sql") with { Synonyms = ["Structured Query Language"] };
await catalog.ImportAsync(new(1, [sqlDefinition]), initial.Version, null, false, cancellation);
var message = new VacancySkillsMessage
{
    Snapshot = Guid.NewGuid(), Direction = "Системный аналитик", VacancyId = "123",
    Required = ["ｓｑｌ", "Structured   Query Language"], Desired = ["sql", "git"], Mentioned = ["Git"],
    KeySkills = ["SQL", "GIT", "New Technology", "new  technology"], UnrecognizedTerms = ["NEW TECHNOLOGY"]
};
Check(await repository.ResolveAsync(message.Key, cancellation) is null, "unprocessed event returns pending instead of empty IDs");
await repository.IngestAsync(message, cancellation);
var result = (await repository.ResolveAsync(message.Key, cancellation))!;
Check(result.Direction == "analyst" && result.Skills.Length == 2, "direction aliases, names, codes and Unicode resolve to canonical IDs");
Check(result.Skills.Single(skill => skill.Code == "sql").Category == "required" &&
    result.Skills.Single(skill => skill.Code == "git").Category == "desired", "one ID keeps the strongest classification");
Check(result.Skills.Single(skill => skill.Code == "sql").Id == await sql.ExecuteScalarAsync<long>("SELECT id FROM skill.skills WHERE code='sql'"),
    "IDs are real database identities");
Check(await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM skill.unrecognized_terms") == 1 &&
    await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM skill.unrecognized_occurrences") == 1,
    "unknown aliases in one vacancy produce one pending occurrence");
await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => new VacancySkillsRepository(database).IngestAsync(message, cancellation)));
Check(await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM skill.vacancy_ingestions") == 1 &&
    await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM skill.unrecognized_occurrences") == 1,
    "concurrent replicas and redelivery are idempotent");
message.Required = ["git"]; message.Desired = ["sql"];
await repository.IngestAsync(message, cancellation);
Check((await repository.ResolveAsync(message.Key, cancellation))!.Skills.SequenceEqual(result.Skills),
    "the first committed resolution remains immutable on changed duplicate delivery");
message.Direction = "qa";
await repository.IngestAsync(message, cancellation);
message.Snapshot = Guid.NewGuid();
await repository.IngestAsync(message, cancellation);
Check(await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM skill.vacancy_ingestions") == 3 &&
    await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM skill.unrecognized_occurrences") == 3,
    "directions and subsequent collection runs have independent ingestion identities");
Check((await catalog.GetAsync(cancellation)).Skills.Length == initial.Skills.Length,
    "unrecognized terms do not silently create canonical skills");
var invalid = new VacancySkillsMessage { Snapshot = Guid.NewGuid(), Direction = "qa", VacancyId = "bad", Required = null! };
await Reject<ArgumentException>(() => repository.IngestAsync(invalid, cancellation), "null arrays are rejected without a partial write");
invalid.Required = ["missing-classifier-code"];
await Reject<InvalidOperationException>(() => repository.IngestAsync(invalid, cancellation), "missing classifier codes leave the event unacknowledged");
Check(await repository.ResolveAsync(invalid.Key, cancellation) is null, "missing code rollback leaves no ready resolution");
await Reject<CatalogConflictException>(() => catalog.ImportAsync(new(1,
    [new("new-code", "Other", ["requirements-analysis"], ["qa"], [])]), null, null, false, cancellation),
    "import rejects aliases that shadow another canonical code");
var current = await catalog.GetAsync(cancellation);
await catalog.ImportAsync(new(1, [sqlDefinition with { Synonyms = ["Structured Query Language", "New Technology"] }]),
    current.Version, null, false, cancellation);
message.Snapshot = Guid.NewGuid(); message.Required = []; message.Desired = []; message.Mentioned = [];
message.KeySkills = ["NEW TECHNOLOGY"]; message.UnrecognizedTerms = ["new technology"];
await repository.IngestAsync(message, cancellation);
var afterImport = (await repository.ResolveAsync(message.Key, cancellation))!;
Check(afterImport.Skills.Single() is { Code: "sql", Category: "mentioned" }, "new imports resolve subsequent raw tags to the existing ID");
Check(await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM skill.unrecognized_occurrences") == 3,
    "resolved terms stop adding unknown occurrences without deleting historical evidence");
var savedVersion = (await catalog.GetAsync(cancellation)).Version;
await catalog.SeedIfEmptyAsync(cancellation);
Check((await catalog.GetAsync(cancellation)).Version == savedVersion, "ingestion and restarts do not reseed or change the catalog version");

var reviews = new UnrecognizedTermsRepository(database);
VacancySkillsMessage Unknown(string term) => new()
{
    Snapshot = Guid.NewGuid(), Direction = "qa", VacancyId = "review-fixture", KeySkills = [term]
};
var rejectedMessage = Unknown("Rejected review fixture");
await repository.IngestAsync(rejectedMessage, cancellation);
var pending = await reviews.ListAsync(new(Query: "Rejected review fixture"), cancellation);
var rejectedTerm = pending.Items.Single();
var actor = Guid.NewGuid();
await reviews.RejectAsync(rejectedTerm.Id, new(rejectedTerm.Revision, "Не навык"), actor, cancellation);
rejectedMessage.Snapshot = Guid.NewGuid();
await repository.IngestAsync(rejectedMessage, cancellation);
Check((await reviews.ListAsync(new(Query: "Rejected review fixture"), cancellation)).Total == 0 &&
    (await reviews.ListAsync(new(Query: "Rejected review fixture", Status: "rejected"), cancellation)).Total == 1,
    "rejected decisions survive a new Kafka occurrence without deleting evidence");

var linkedMessage = Unknown("Linked review fixture");
await repository.IngestAsync(linkedMessage, cancellation);
var page = await reviews.ListAsync(new(Query: "Linked review fixture"), cancellation);
var linkedTerm = page.Items.Single();
await reviews.LinkAsync(linkedTerm.Id, new(linkedTerm.Revision, page.CatalogVersion, "sql"), actor, cancellation);
linkedMessage.Snapshot = Guid.NewGuid();
await repository.IngestAsync(linkedMessage, cancellation);
Check((await repository.ResolveAsync(linkedMessage.Key, cancellation))!.Skills.Single().Code == "sql",
    "a reviewed alias resolves subsequent ingestion to an existing numeric ID");
// An explicit later catalogue edit may remove an alias. A real new unknown occurrence
// reopens its queue entry with a new revision; the previous review audit stays intact.
var beforeRemoval = await catalog.GetAsync(cancellation);
var sqlWithoutReviewedAlias = beforeRemoval.Skills.Single(item => item.Code == "sql") with
{
    Synonyms = beforeRemoval.Skills.Single(item => item.Code == "sql").Synonyms
        .Where(value => value != "Linked review fixture").ToArray()
};
await catalog.ImportAsync(new(1, [sqlWithoutReviewedAlias]), beforeRemoval.Version, actor, false, cancellation);
linkedMessage.Snapshot = Guid.NewGuid();
await repository.IngestAsync(linkedMessage, cancellation);
var reopened = (await reviews.ListAsync(new(Query: "Linked review fixture"), cancellation)).Items.Single();
Check(reopened.Status == "pending" && reopened.Revision == 2 && reopened.SkillCode is null &&
    await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM skill.unrecognized_reviews WHERE term_id=@Id", new { reopened.Id }) == 1,
    "removing an alias reopens future unknown occurrences without losing review history");

// Structured tags from verified HH vacancies populate the catalogue in the same Kafka transaction.
VacancySkillsMessage Automatic(string tag) => new()
{
    Snapshot = Guid.NewGuid(), Direction = "qa", VacancyId = "automatic-" + Guid.NewGuid(),
    Source = "hh.ru", ClassifierVersion = "hh-key-skills-v1", DirectionRelevant = true,
    Title = "QA Engineer", Directions = ["124"], Required = ["sql"], KeySkills = ["SQL", tag]
};
var autoCount = (await catalog.GetAsync(cancellation)).Skills.Length;
var auto = Automatic("OpenTelemetry AutoFixture");
auto.KeySkills = ["SQL", "OpenTelemetry AutoFixture", "ｏｐｅｎｔｅｌｅｍｅｔｒｙ   ａｕｔｏｆｉｘｔｕｒｅ"];
auto.UnrecognizedTerms = ["NEVER IMPORT DESCRIPTION WORDS"];
await repository.IngestAsync(auto, cancellation);
var autoCatalog = await catalog.GetAsync(cancellation);
var autoSkill = autoCatalog.Skills.Single(skill => skill.Name == "OpenTelemetry AutoFixture");
var automatic = (await repository.ResolveAsync(auto.Key, cancellation))!;
Check(autoCatalog.Skills.Length == autoCount + 1 && autoSkill.Code.StartsWith("hh-") && autoSkill.Directions.SequenceEqual(["qa"]) && autoSkill.BasicFor.Length == 0,
    "verified structured HH tags create one specialized skill with stable code and observed direction");
Check(automatic.Classification is { StructureRecognized: true, ClassifierVersion: "hh-key-skills-auto-v2" } &&
    automatic.Classification.CatalogVersion == autoCatalog.Version && automatic.Skills.All(skill => skill.Category == "required") &&
    automatic.Skills.Single(skill => skill.Code == autoSkill.Code).Id > 0 && automatic.Classification.Required.Length == 2,
    "the same event receives real IDs and complete classification without a second collection");
Check(!autoCatalog.Skills.Any(skill => skill.Name.Contains("NEVER IMPORT")) &&
    await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM skill.automatic_skill_sources WHERE snapshot=@Snapshot", auto) == 1,
    "description terms are never auto-imported and each new skill has source provenance");
await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => new VacancySkillsRepository(database).IngestAsync(auto, cancellation)));
Check((await catalog.GetAsync(cancellation)).Version == autoCatalog.Version &&
    (await repository.ResolveAsync(auto.Key, cancellation))!.Classification!.Required.SequenceEqual(automatic.Classification!.Required),
    "parallel replay neither duplicates auto skills nor bumps the catalogue version");
var again = Automatic("OPENTELEMETRY AUTOFIXTURE");
await repository.IngestAsync(again, cancellation);
Check((await repository.ResolveAsync(again.Key, cancellation))!.Skills.Single(skill => skill.Code == autoSkill.Code).Id == automatic.Skills.Single(skill => skill.Code == autoSkill.Code).Id &&
    (await catalog.GetAsync(cancellation)).Version == autoCatalog.Version,
    "subsequent collections reuse normalized names and existing IDs");
var rejectedAuto = Automatic("Rejected review fixture");
await repository.IngestAsync(rejectedAuto, cancellation);
Check((await repository.ResolveAsync(rejectedAuto.Key, cancellation))!.Classification is { StructureRecognized: false } &&
    !(await catalog.GetAsync(cancellation)).Skills.Any(skill => skill.Name == "Rejected review fixture"),
    "an administrator rejection blocks automatic creation and keeps the vacancy excluded");
var industrial = Automatic("Never create industrial fixture"); industrial.Title = "Контролер ОТК"; industrial.Directions = ["149"];
await repository.IngestAsync(industrial, cancellation);
Check((await repository.ResolveAsync(industrial.Key, cancellation))!.Classification is null &&
    !(await catalog.GetAsync(cancellation)).Skills.Any(skill => skill.Name == "Never create industrial fixture"),
    "professional relevance is independently verified instead of trusting an incoming true flag");
var notHh = Automatic("Never create other source fixture"); notHh.Source = "other";
await repository.IngestAsync(notHh, cancellation);
Check((await repository.ResolveAsync(notHh.Key, cancellation))!.Classification is null,
    "other sources and old unstructured events retain explicit review behavior");
var emptyAuto = Automatic("unused"); emptyAuto.KeySkills = []; emptyAuto.Required = [];
await repository.IngestAsync(emptyAuto, cancellation);
Check((await repository.ResolveAsync(emptyAuto.Key, cancellation))!.Classification is { StructureRecognized: false, Issues: ["no-key-skills"] },
    "an empty HH skill list never becomes an eligible zero-requirement vacancy");

var beforeRollback = await catalog.GetAsync(cancellation);
var rollbackAuto = Automatic("Atomic rollback fixture"); rollbackAuto.VacancyId = "reject-automatic-transaction";
await sql.ExecuteAsync("ALTER TABLE skill.vacancy_ingestions ADD CONSTRAINT test_auto_rollback CHECK(vacancy_id <> 'reject-automatic-transaction')");
try
{
    await Reject<PostgresException>(() => repository.IngestAsync(rollbackAuto, cancellation), "a downstream storage error aborts automatic import");
    var rolledBack = await catalog.GetAsync(cancellation);
    Check(rolledBack.Version == beforeRollback.Version && rolledBack.Skills.Length == beforeRollback.Skills.Length &&
        await repository.ResolveAsync(rollbackAuto.Key, cancellation) is null &&
        await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM skill.automatic_skill_sources WHERE snapshot=@Snapshot", rollbackAuto) == 0,
        "automatic skills, catalogue version, provenance and ID resolution roll back together");
}
finally { await sql.ExecuteAsync("ALTER TABLE skill.vacancy_ingestions DROP CONSTRAINT test_auto_rollback"); }

// HTTP failure and response validation must not turn missing IDs into a successful empty batch.
var vacancy = new VacancyService.Application.Dto.VacancyProcessedMessage
{ Snapshot = Guid.NewGuid(), VacancyId = "http", Required = ["sql"], ClassifierVersion = "rules-v1" };
var handler = new ReplyHandler();
using var client = new HttpClient(handler) { BaseAddress = new Uri("http://skill-service/") };
var resolver = new HttpVacancySkillResolver(client);
handler.Status = HttpStatusCode.Conflict;
await Reject<SkillsNotReadyException>(() => resolver.ResolveAsync(vacancy, "qa", cancellation), "HTTP 409 means pending and retries are allowed");
handler.Status = HttpStatusCode.ServiceUnavailable;
await Reject<SkillsNotReadyException>(() => resolver.ResolveAsync(vacancy, "qa", cancellation), "HTTP 503 cannot discard requirements");
handler.Status = HttpStatusCode.OK; handler.Body = "{}";
await Reject<SkillsNotReadyException>(() => resolver.ResolveAsync(vacancy, "qa", cancellation), "malformed resolution is rejected");
handler.Body = System.Text.Json.JsonSerializer.Serialize(new { vacancy.Snapshot, Direction = "qa", vacancy.VacancyId, Skills = Array.Empty<object>() });
await Reject<SkillsNotReadyException>(() => resolver.ResolveAsync(vacancy, "qa", cancellation), "incomplete IDs cannot satisfy a classified vacancy");
handler.Body = System.Text.Json.JsonSerializer.Serialize(new { vacancy.Snapshot, Direction = "qa", vacancy.VacancyId, Skills = new[] { new { Id = 11, Code = "sql", Category = "required" } } });
Check((await resolver.ResolveAsync(vacancy, "qa", cancellation)).Skills.Single().Id == 11, "valid HTTP resolution preserves IDs and category");
handler.Body = "{";
await Reject<SkillsNotReadyException>(() => resolver.ResolveAsync(vacancy, "qa", cancellation), "invalid JSON is a dependency failure");
using var cancel = new CancellationTokenSource(); cancel.Cancel();
await Reject<OperationCanceledException>(() => resolver.ResolveAsync(vacancy, "qa", cancel.Token), "shutdown cancellation is not retried as a dependency error");
Console.WriteLine($"RESULT {passed} skill ingestion checks passed");

sealed class ReplyHandler : HttpMessageHandler
{
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public string Body { get; set; } = "{}";
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.RequestUri!.AbsolutePath != "/internal/skills/vacancies/resolve" || request.Headers.Authorization is not null)
            throw new Exception("Unexpected internal request");
        return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body, System.Text.Encoding.UTF8, "application/json") });
    }
}
