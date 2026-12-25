using System.Text.Json;
using Dapper;
using FluentMigrator.Runner;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using RecommendationService.Domain;
using RecommendationService.Infrastructure;
using VacancyCollectorService.Application.Interfaces;
using VacancyCollectorService.Application.Models;
using VacancyCollectorService.Application.Options;
using VacancyCollectorService.Application.Services;
using VacancyCollectorService.Domain.Dto;
using VacancyService.Application.Dto;
using VacancyService.Application.Interfaces;
using VacancyService.Application.Services;
using VacancyService.Infrastructure.Configurations;
using VacancyService.Infrastructure.Repositories;
using VacancyService.Domain.Models;
using Raw = VacancyCollectorService.Domain.Messages.VacancyRawMessage;
using ProcessingRaw = VacancyProcessingService.Domain.Messages.VacancyRawMessage;
using Processor = VacancyProcessingService.Application.Services.VacancyProcessor;

var connection = Environment.GetEnvironmentVariable("VACANCY_TEST_CONNECTION")
    ?? throw new InvalidOperationException("VACANCY_TEST_CONNECTION is required.");
if (!new NpgsqlConnectionStringBuilder(connection).Database!.StartsWith("skill_day_vacancy_test_"))
    throw new InvalidOperationException("Use an isolated test database.");
var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
{
    ["ConnectionStrings:DefaultConnection"] = connection, ["Kafka:Enabled"] = "false"
}).Build();
await using var provider = new ServiceCollection().AddVacancyInfrastructure(configuration).BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();
var runner = scope.ServiceProvider.GetRequiredService<IMigrationRunner>();
runner.MigrateUp(20261017191900);
await using var db = NpgsqlDataSource.Create(connection);
await using (var sql = await db.OpenConnectionAsync())
{
    // A pre-upgrade row must survive the additive migration.
    await sql.ExecuteAsync("INSERT INTO vacancy.vacancy_snapshots(collected_at) VALUES ('2026-01-01')");
}
runner.MigrateUp(); runner.MigrateUp();
var repository = new VacancyIngestionRepository(db);
var manager = new VacancyManager(repository, new TestSkillResolver());
DateTimeOffset date = DateTimeOffset.UtcNow.UtcDateTime.Date.AddDays(-10);
var passed = 0;
void Check(bool valid, string message) { if (!valid) throw new Exception(message); passed++; Console.WriteLine("PASS " + message); }
async Task Reject<T>(Func<Task> action, string message) where T : Exception
{
    try { await action(); } catch (T) { Check(true, message); return; }
    throw new Exception("Expected " + typeof(T).Name + ": " + message);
}
VacancyProcessedMessage Job(Guid id, string vacancyId = "job", string direction = "analyst") => new()
{
    Snapshot = id, Direction = direction, CollectedAt = date, VacancyId = vacancyId,
    Title = "Системный аналитик", Region = "Москва", Area = "1", Url = "https://hh.ru/vacancy/123",
    KeySkills = ["SQL", "Git"], Description = "PRIVATE EMPLOYER DESCRIPTION"
};
VacancyProcessedMessage Done(Guid id, int count, string direction = "analyst") => new()
{
    Type = "snapshot-completed", Snapshot = id, Direction = direction, CollectedAt = date,
    ExpectedVacancies = count
};
var token = CancellationToken.None;
Check(await repository.IsReadyAsync(token), "migrations are repeatable and readiness checks the schema");
await using (var sql = await db.OpenConnectionAsync())
    Check(await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM vacancy.vacancy_snapshots WHERE external_id IS NULL") == 1,
        "migration preserves historical snapshots");
Check(await repository.LatestAsync("analyst", token) is null, "no completed snapshot is distinct from an empty slice");

var first = Guid.NewGuid();
await manager.ProcessVacancy(Done(first, 2), token);
await manager.ProcessVacancy(Job(first, "a"), token);
Check(await repository.LatestAsync("analyst", token) is null, "early completion marker does not expose a partial snapshot");
await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => new VacancyManager(new VacancyIngestionRepository(db), new TestSkillResolver()).ProcessVacancy(Job(first, "a"), token)));
await manager.ProcessVacancy(Job(first, "b"), token);
var latest = (await repository.LatestAsync("analyst", token))!;
Check(latest.Vacancies.Length == 2 && latest.SnapshotId == first.ToString(), "parallel replay and new consumers do not duplicate vacancies or snapshots");
Check(latest.CollectedAt == date && latest.CollectedAt.Offset == TimeSpan.Zero, "snapshot date retains UTC and its original instant");
Check(latest.Vacancies.All(job => job.AreaId == "1"), "stored HH area IDs survive snapshot projection for precise geographic filtering");
await Reject<ArgumentException>(() => manager.ProcessVacancy(Job(first, "unexpected-extra"), token), "extra records cannot invalidate an already complete snapshot");
Check(latest.Vacancies.All(job => !job.StructureRecognized && job.Required.Length == 0 && job.Mentioned.SequenceEqual(new[] { "SQL", "Git" })),
    "unclassified HH key skills remain mentions and do not become mandatory requirements");
Check(!JsonSerializer.Serialize(latest).Contains("PRIVATE EMPLOYER"), "the recommendation contract omits descriptions and quotes");

var second = Guid.NewGuid(); date = date.AddDays(1);
await manager.ProcessVacancy(Job(second), token);
Check((await repository.LatestAsync("analyst", token))!.SnapshotId == first.ToString(), "a newer incomplete run leaves the previous complete snapshot visible");
await manager.ProcessVacancy(Done(second, 1), token);
await Reject<ArgumentException>(() => manager.ProcessVacancy(Done(second, 5), token), "conflicting completion markers cannot change a sealed count");
Check((await new VacancyIngestionRepository(db).LatestAsync("analyst", token))!.SnapshotId == second.ToString(), "the latest complete slice survives repository recreation");
await manager.ProcessVacancy(Job(second, direction: "qa"), token);
Check(await repository.LatestAsync("qa", token) is null, "snapshot completion is isolated by direction");
await manager.ProcessVacancy(Done(second, 1, "qa"), token);
Check((await repository.LatestAsync("qa", token))!.Vacancies[0].Direction == "qa", "one external vacancy can belong to separate direction slices");

var empty = Guid.NewGuid(); date = date.AddDays(1);
await manager.ProcessVacancy(Done(empty, 0), token);
Check((await repository.LatestAsync("analyst", token))!.Vacancies.Length == 0, "an explicitly completed zero-result slice replaces stale data");
var invalid = Job(Guid.NewGuid()); invalid.Direction = "unknown";
await Reject<ArgumentException>(() => manager.ProcessVacancy(invalid, token), "unknown directions are rejected");
invalid = Job(Guid.NewGuid()); invalid.Required = null!;
await Reject<ArgumentException>(() => manager.ProcessVacancy(invalid, token), "null requirements are rejected before storage");
var rolledBackId = Guid.NewGuid(); var bad = Job(rolledBackId); bad.WorkFormat = new string('x', 101);
await Reject<PostgresException>(() => manager.ProcessVacancy(bad, token), "a failed vacancy insert rolls back snapshot creation");
await using (var sql = await db.OpenConnectionAsync())
    Check(await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM vacancy.vacancy_snapshots WHERE external_id=@Id", new { Id = rolledBackId }) == 0,
        "rollback leaves no orphan snapshot");

// Old payloads acquire a derived title grade on read without changing their stored events.
date = date.AddDays(1); var legacyGradeId = Guid.NewGuid();
var legacyJunior = Job(legacyGradeId, "legacy-junior"); legacyJunior.Title = "Junior системный аналитик";
var legacyAmbiguous = Job(legacyGradeId, "legacy-ambiguous"); legacyAmbiguous.Title = "Middle/Senior системный аналитик";
var legacyExperience = Job(legacyGradeId, "legacy-experience"); legacyExperience.Experience = "Более 6 лет";
var legacyPinned = Job(legacyGradeId, "legacy-pinned"); legacyPinned.Title = "Junior системный аналитик"; legacyPinned.Level = "senior";
foreach (var entry in new[] { legacyJunior, legacyAmbiguous, legacyExperience, legacyPinned })
{ entry.StructureRecognized = true; entry.Required = ["SQL"]; await manager.ProcessVacancy(entry, token); }
await manager.ProcessVacancy(Done(legacyGradeId, 4), token);
var legacyLevels = (await repository.LatestAsync("analyst", token))!;
Check(legacyLevels.Vacancies.Single(job => job.Id == "legacy-junior").Level == "junior" &&
    legacyLevels.Vacancies.Single(job => job.Id == "legacy-pinned").Level == "senior" &&
    legacyLevels.Vacancies.Count(job => job.Level == "unspecified") == 2,
    "title projection fills unknown legacy grades, preserves explicit grades and leaves ambiguous grades unspecified");
var legacyContract = JsonSerializer.Deserialize<RecommendationService.Domain.VacancySnapshot>(
    JsonSerializer.Serialize(legacyLevels, new JsonSerializerOptions(JsonSerializerDefaults.Web)), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
var gradeProfile = new PlanProfile(Guid.NewGuid(), "analyst", "junior", ["Москва"], ["Git"], 1);
var gradeCatalog = new SkillCatalog(1, 1, [new("sql", "SQL", [], ["analyst"], []), new("git", "Git", [], ["analyst"], [])]);
Check(PlanCalculator.Calculate(gradeProfile, gradeCatalog, legacyContract, "vacancy-service", null).Total == 1,
    "roadmap level filtering uses the derived legacy grade");
await using (var sql = await db.OpenConnectionAsync())
    Check(await sql.ExecuteScalarAsync<string>("SELECT payload->>'level' FROM vacancy.vacancies WHERE external_id='legacy-junior'") == "unspecified",
        "derived grades do not rewrite stored Kafka payloads");

Check(PlanCalculator.Calculate(gradeProfile with { Level = "middle" }, gradeCatalog, legacyContract, "vacancy-service", null).Total == 1 &&
    PlanCalculator.Calculate(gradeProfile with { Level = "senior" }, gradeCatalog, legacyContract, "vacancy-service", null).Total == 2 &&
    PlanCalculator.Calculate(gradeProfile with { Level = "unspecified" }, gradeCatalog, legacyContract, "vacancy-service", null).Total == 1,
    "explicit grade alternatives match both filters; only genuinely unknown grades match unspecified");
date = date.AddDays(1); var projectionId = Guid.NewGuid();
var fromDescription = Job(projectionId, "description-grade"); fromDescription.Description = "<p>Грейд: Middle</p>";
fromDescription.Required = ["SQL"]; fromDescription.StructureRecognized = true;
var oldPolicy = Job(projectionId, "old-policy"); oldPolicy.Title = "Middle/Senior системный аналитик";
oldPolicy.LevelClassifierVersion = "hh-title-level-v1"; oldPolicy.Required = ["SQL"]; oldPolicy.StructureRecognized = true;
await manager.ProcessVacancy(fromDescription, token); await manager.ProcessVacancy(oldPolicy, token);
await manager.ProcessVacancy(Done(projectionId, 2), token);
var projected = (await repository.LatestAsync("analyst", token))!;
Check(projected.Vacancies.Single(job => job.Id == "description-grade") is { Level: "middle", LevelSource: "description" } &&
    projected.Vacancies.Single(job => job.Id == "old-policy").Levels!.SequenceEqual(new[] { "middle", "senior" }),
    "retained descriptions and old automatic policy acquire the new grade projection immediately");
var publicProjection = JsonSerializer.SerializeToElement(projected, new JsonSerializerOptions(JsonSerializerDefaults.Web));
Check(publicProjection.GetProperty("vacancies").EnumerateArray().All(job => !job.TryGetProperty("description", out _) && !job.TryGetProperty("employer", out _)),
    "using description grade fields does not expose employer text in the HTTP response");
await using (var sql = await db.OpenConnectionAsync())
    Check(await sql.ExecuteScalarAsync<string>("SELECT payload->>'levelClassifierVersion' FROM vacancy.vacancies WHERE external_id='old-policy'") == "hh-title-level-v1",
        "projecting a newer policy never rewrites persisted events");

// Keep all source records for completion accounting, but exclude industrial roles from recommendations.
var relevanceId = Guid.NewGuid();
var qaGood = Job(relevanceId, "software", "qa"); qaGood.Title = "Тестировщик"; qaGood.Directions = ["124"];
var qaBad = Job(relevanceId, "industrial", "qa"); qaBad.Title = "Тестировщик / контролер ОТК"; qaBad.Directions = ["149"];
foreach (var entry in new[] { qaGood, qaBad })
{ entry.Required = ["SQL"]; entry.StructureRecognized = true; await manager.ProcessVacancy(entry, token); }
await manager.ProcessVacancy(Done(relevanceId, 2, "qa"), token);
var relevanceDocument = (await repository.LatestAsync("qa", token))!;
Check(relevanceDocument.Vacancies.Length == 2 && relevanceDocument.DirectionClassifierVersion == "hh-direction-v1" &&
    !relevanceDocument.Vacancies.Single(job => job.Id == "industrial").DirectionRelevant,
    "role rejection preserves snapshot completion counts and marks non-IT jobs explicitly");
var relevanceContract = JsonSerializer.Deserialize<RecommendationService.Domain.VacancySnapshot>(
    JsonSerializer.Serialize(relevanceDocument, new JsonSerializerOptions(JsonSerializerDefaults.Web)), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
var relevancePlan = PlanCalculator.Calculate(gradeProfile with { Direction = "qa", Level = "all", Regions = [] }, gradeCatalog, relevanceContract, "vacancy-service", null);
Check(relevancePlan.Total == 1 && relevancePlan.ExcludedVacancies == 1 && relevancePlan.Jobs.Single().Id == "software",
    "industrial vacancies with recognized SQL cannot enter coverage, roadmap or evidence");

// Persist a mixed fixture for API tests, including the classifier's excluded state.
date = date.AddDays(1); var apiId = Guid.NewGuid();
var recognized = Job(apiId, "recognized"); recognized.StructureRecognized = true; recognized.Required = ["SQL"];
var unrecognized = Job(apiId, "unrecognized"); unrecognized.Url = "javascript:alert(1)";
await manager.ProcessVacancy(recognized, token); await manager.ProcessVacancy(unrecognized, token);
await manager.ProcessVacancy(Done(apiId, 2), token);
var snapshotJson = JsonSerializer.Serialize(await repository.LatestAsync("analyst", token), new JsonSerializerOptions(JsonSerializerDefaults.Web));
var snapshot = JsonSerializer.Deserialize<RecommendationService.Domain.VacancySnapshot>(snapshotJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
Check(SourceValidation.Snapshot(snapshot), "real HTTP snapshot projection satisfies RecommendationService validation");
var profile = new PlanProfile(Guid.NewGuid(), "analyst", "all", ["Москва"], ["Git"], 1);
var catalog = new SkillCatalog(1, 1, [new("sql", "SQL", [], ["analyst"], []), new("git", "Git", [], ["analyst"], [])]);
var plan = PlanCalculator.Calculate(profile, catalog, snapshot, "vacancy-service", null);
Check(plan.Total == 1 && plan.Covered == 0 && plan.ExcludedVacancies == 1 && plan.Steps[0].Gain == 1 && plan.Steps[0].Metrics[0].BasisIds.Length == 1,
    "stored recognized requirements produce consistent coverage, gain and evidence; unrecognized jobs are excluded");
Check(PlanCalculator.Calculate(profile with { Level = "junior" }, catalog, snapshot, "vacancy-service", null).Total == 0,
    "unspecified levels are not guessed from years of experience");

// Exercise the actual collector and processor, passing their JSON contracts through serialization.
async Task<List<Raw>> Collect(bool fail = false, bool emptyResult = false)
{
    var published = new RecordingProducer();
    var collector = new VacancyCollectionService(new FakeClient(fail, emptyResult), published,
        new CollectorOptions { Professions = ["Системный аналитик"], PageSize = 100 },
        NullLogger<VacancyCollectionService>.Instance, new CollectionExecutionLock());
    await collector.CollectAsync(token);
    return published.Messages;
}
var messages = await Collect();
Check(messages.Count == 2 && messages[1].Type == "snapshot-completed" && messages[1].ExpectedVacancies == 1 && messages[0].CollectedAt == messages[1].CollectedAt,
    "collector deduplicates results and seals the direction with a common timestamp and count");
Check(!(await Collect(fail: true)).Any(message => message.Type == "snapshot-completed"), "a failed details download never publishes a complete slice");
Check((await Collect(emptyResult: true)).Single().ExpectedVacancies == 0, "collector seals a genuinely empty result");
var processor = new Processor();
var classification = new VacancyProcessingService.Application.Services.VacancyClassification(new FixedCatalogSource());
foreach (var message in messages.AsEnumerable().Reverse())
{
    var rawJson = JsonSerializer.Serialize(message, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    var processed = processor.Process(JsonSerializer.Deserialize<ProcessingRaw>(rawJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!);
    await classification.ApplyAsync(processed, token);
    var storageMessage = JsonSerializer.Deserialize<VacancyProcessedMessage>(JsonSerializer.Serialize(processed))!;
    await manager.ProcessVacancy(storageMessage, token);
}
var collected = (await repository.LatestAsync("analyst", token))!;
Check(collected.SnapshotId == messages[0].Snapshot.ToString() && collected.Vacancies[0] is { Region: "Москва", Remote: true, StructureRecognized: true } &&
    collected.Vacancies[0].Required.SequenceEqual(["git", "sql"]) && collected.Vacancies[0].Desired.Length == 0,
    "collector to processor to storage preserves direction, region, remote flag and completion across reversed delivery");
var classifiedSnapshot = JsonSerializer.Deserialize<RecommendationService.Domain.VacancySnapshot>(
    JsonSerializer.Serialize(collected, new JsonSerializerOptions(JsonSerializerDefaults.Web)), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
var classifiedPlan = PlanCalculator.Calculate(profile, catalog, classifiedSnapshot, "vacancy-service", null);
Check(classifiedPlan.Total == 1 && classifiedPlan.Covered == 0 && classifiedPlan.Steps[0].Gain == 1 &&
    classifiedPlan.Steps[0].Metrics[0].BasisIds.SequenceEqual(["123"]),
    "actual classification output drives roadmap gain and its matching evidence");
await using (var sql = await db.OpenConnectionAsync())
    Check(await sql.ExecuteScalarAsync<string>("SELECT payload->>'classifierVersion' FROM vacancy.vacancies WHERE external_id='123' AND payload IS NOT NULL LIMIT 1") == VacancyProcessingService.Domain.Classification.KeySkillClassifier.Version,
        "classification metadata survives storage without becoming public vacancy text");
await Reject<ArgumentException>(() => Task.Run(() => processor.Process(new ProcessingRaw { Type = "bad" })), "invalid stream contracts fail explicitly");
// Review flags are separate from immutable messages: Kafka replay and a new
// collection cannot clear an administrator's decision for the same HH ID.
date = DateTimeOffset.UtcNow;
var reviewRepository = new VacancyReviewRepository(db);
var reviewMessage = Job(Guid.NewGuid(), "review-persist");
await manager.ProcessVacancy(reviewMessage, token);
var actor = Guid.NewGuid();
var review = await reviewRepository.SaveAsync("review-persist", new(true, true, 0), actor, token);
await manager.ProcessVacancy(reviewMessage, token);
Check((await reviewRepository.ListAsync(new(Query: "review-persist"), token)).Items.Length == 0,
    "incomplete snapshots remain absent from the review list");
date = date.AddHours(1);
var newReviewMessage = Job(Guid.NewGuid(), "review-persist");
await manager.ProcessVacancy(newReviewMessage, token);
await manager.ProcessVacancy(Done(newReviewMessage.Snapshot, 1), token);
Check((await repository.LatestAsync("analyst", token))!.Vacancies.Single().Excluded,
    "a new collection preserves the same HH vacancy's exclusion");
var reviewedItem = (await reviewRepository.ListAsync(new(Query: "review-persist"), token)).Items.Single();
Check(reviewedItem.NeedsReview && reviewedItem.Revision == review.Revision,
    "Kafka replay and new snapshots preserve the manual-review flag and revision");
await reviewRepository.SaveAsync("review-persist", new(false, false, review.Revision), actor, token);
Check(!(await repository.LatestAsync("analyst", token))!.Vacancies.Single().Excluded,
    "removing manual exclusion restores eligibility without rewriting the snapshot");
// Keep the recognized fixture latest for the HTTP assertions.
date = DateTimeOffset.UtcNow.AddDays(1); var final = Guid.NewGuid();
recognized.Snapshot = final; recognized.CollectedAt = date; unrecognized.Snapshot = final; unrecognized.CollectedAt = date;
await manager.ProcessVacancy(recognized, token); await manager.ProcessVacancy(unrecognized, token);
await manager.ProcessVacancy(Done(final, 2), token);
// ID linkage is atomic, supports old rows on replay, and preserves the first committed event.
await using (var sql = await db.OpenConnectionAsync())
{
    Check(await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM vacancy.vacancy_skills") > 0,
        "vacancies persist numeric skill IDs and categories");
    var linked = Job(Guid.NewGuid(), "links"); linked.Required = ["sql"]; linked.Desired = ["git"];
    await manager.ProcessVacancy(linked, token);
    var linkSql = """
        SELECT string_agg(vs.skill_id || ':' || vs.category, ',' ORDER BY vs.skill_id)
        FROM vacancy.vacancy_skills vs JOIN vacancy.vacancies v ON v.id=vs.vacancy_id
        WHERE v.external_id='links'
        """;
    Check(await sql.ExecuteScalarAsync<string>(linkSql) == "11:required,22:desired", "canonical IDs carry the required/desired categories");
    await sql.ExecuteAsync("""
        DELETE FROM vacancy.vacancy_skills WHERE vacancy_id IN (SELECT id FROM vacancy.vacancies WHERE external_id='links');
        UPDATE vacancy.vacancies SET skills_resolved=false,
          payload=payload-'levelClassifierVersion'-'levelClassificationIssue'-'experienceId' WHERE external_id='links'
        """);
    await manager.ProcessVacancy(linked, token);
    Check(await sql.ExecuteScalarAsync<string>(linkSql) == "11:required,22:desired", "Kafka replay can backfill unchanged historical payloads");
    linked.Required = ["git"]; linked.Desired = ["sql"];
    await manager.ProcessVacancy(linked, token);
    Check(await sql.ExecuteScalarAsync<string>(linkSql) == "11:required,22:desired", "duplicate events cannot change committed categories");

    var failed = Job(Guid.NewGuid(), "duplicate-id-links");
    await Reject<PostgresException>(() => repository.StoreAsync(failed, "analyst",
        [new(11, "sql", "required"), new(11, "sql", "desired")], token), "a link insert failure rolls back the vacancy and snapshot");
    Check(await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM vacancy.vacancies WHERE external_id='duplicate-id-links'") == 0,
        "failed links leave no partially stored vacancy");
    var pending = new VacancyManager(repository, new PendingSkillResolver());
    await Reject<SkillsNotReadyException>(() => pending.ProcessVacancy(Job(Guid.NewGuid(), "pending"), token),
        "pending SkillService ingestion prevents vacancy persistence");
    Check(await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM vacancy.vacancies WHERE external_id='pending'") == 0,
        "pending ID resolution leaves the snapshot incomplete");
    await pending.ProcessVacancy(Done(Guid.NewGuid(), 0, "qa"), token);
    Check(true, "completion markers do not depend on SkillService");
}
Console.WriteLine($"RESULT {passed} checks passed");

sealed class RecordingProducer : IVacancyProducer
{
    public List<Raw> Messages { get; } = [];
    public Task ProduceAsync(Raw message, CancellationToken cancellation)
    { lock (Messages) Messages.Add(message); return Task.CompletedTask; }
}
sealed class FakeClient(bool fail, bool empty) : IVacancyClient
{
    public Task<VacancySearchResult> FetchGeneralVacancies(string profession, Dictionary<string, string?> query, CancellationToken cancellation) =>
        Task.FromResult(new VacancySearchResult
        {
            Data = new VacancyAnswerDto { Found = empty ? 0 : 2, Items = empty ? [] : [new() { ExternalId = "123" }, new() { ExternalId = "123" }] },
            RawVacancies = empty ? [] : [Vacancy, Vacancy]
        });
    public Task<string?> FetchVacancyDetails(long id, CancellationToken cancellation) =>
        Task.FromResult<string?>(fail ? null : """{"description":"<h3>Требования</h3><p>Знание SQL</p><h3>Будет плюсом</h3><p>Git</p>","key_skills":[{"name":"SQL"},{"name":"Git"}]}""");
    private const string Vacancy = """{"id":"123","name":"Системный аналитик","area":{"id":"1","name":"Москва"},"work_format":[{"id":"REMOTE","name":"Удалённо"}],"alternate_url":"https://hh.ru/vacancy/123"}""";
}

sealed class FixedCatalogSource : VacancyProcessingService.Application.Interfaces.ISkillCatalogSource
{
    public Task<VacancyProcessingService.Domain.Classification.SkillDictionary> GetAsync(CancellationToken cancellation) =>
        Task.FromResult(new VacancyProcessingService.Domain.Classification.SkillDictionary(new(1, 1,
            [new("sql", "SQL", []), new("git", "Git", [])])));
}

sealed class TestSkillResolver : IVacancySkillResolver
{
    public Task<ResolvedVacancySkills> ResolveAsync(VacancyProcessedMessage message, string direction, CancellationToken cancellation)
    {
        var result = new Dictionary<long, ResolvedVacancySkill>();
        foreach (var (terms, category) in new[]
        {
            (message.Required, "required"), (message.Desired, "desired"), (message.Mentioned, "mentioned"),
            (message.KeySkills.ToArray(), "mentioned")
        })
        foreach (var term in terms)
        {
            var code = term.ToLowerInvariant(); var id = code == "sql" ? 11 : 22;
            result.TryAdd(id, new(id, code, category));
        }
        return Task.FromResult(new ResolvedVacancySkills(result.Values.ToArray()));
    }
}

sealed class PendingSkillResolver : IVacancySkillResolver
{
    public Task<ResolvedVacancySkills> ResolveAsync(VacancyProcessedMessage message, string direction, CancellationToken cancellation) =>
        throw new SkillsNotReadyException("pending");
}
