using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Domain.Classification;
using VacancyProcessingService.Domain.Messages;
using VacancyProcessingService.Infrastructure.Clients;
using VacancyProcessingService.Infrastructure.Configurations;

namespace VacancyProcessingService.Infrastructure.Services;

public sealed record AiSkillReview(string Status, string? Issue, string InputHash, string Model,
    string Version, DateTimeOffset CheckedAt, Guid Snapshot, string VacancyId, string Direction,
    long CatalogVersion, AiSkillCandidate[] Skills);

// Separate audit files deliberately never modify the message or the canonical
// catalogue. A failed pilot must not stall normal ingestion or grant coverage.
public sealed class AiSkillPilot(IAiSkillExtractor extractor, AiSkillOptions options, TimeProvider clock,
    ILogger<AiSkillPilot> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AiSkillReview> ReviewAsync(VacancyProcessedMessage message, SkillDictionary dictionary,
        CancellationToken cancellation, bool explicitRun = false)
    {
        var now = clock.GetUtcNow();
        AiSkillReview Result(string status, string? issue = null, string hash = "", AiSkillCandidate[]? skills = null) =>
            new(status, issue, hash, AiSkillOptions.Model, ZaiSkillExtractor.Version, now,
                message.Snapshot, message.VacancyId, message.Direction, dictionary.Version, skills ?? []);
        if (!options.Enabled && !explicitRun) return Result("disabled");
        options.Validate(requireKey: true);
        if (message.Type != "vacancy" || message.Source != "hh.ru" || message.DirectionRelevant != true ||
            message.KeySkills is not { Count: 0 } || message.VacancyId is not { Length: > 0 and <= 128 } ||
            message.Title is not { Length: > 0 and <= 512 } || message.Direction is not ("analyst" or "csharp" or "qa") ||
            string.IsNullOrWhiteSpace(message.Description))
            return Result("skipped", "not-eligible");
        if (message.Description.Length > options.MaxDescriptionChars) return Result("skipped", "description-too-large");
        cancellation.ThrowIfCancellationRequested();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            message.VacancyId, message.Direction, message.Title, message.Description, dictionary.Version,
            Model = AiSkillOptions.Model, Parser = ZaiSkillExtractor.Version
        }, Json)))).ToLowerInvariant();
        try
        {
            Directory.CreateDirectory(options.CacheDirectory);
            using var gate = await AcquireAsync(cancellation);
            if (gate is null) return Result("skipped", "pilot-busy", key);
            var file = Path.Combine(options.CacheDirectory, key + ".json");
            if (File.Exists(file))
            {
                if (new FileInfo(file).Length > 131072) return Result("unavailable", "invalid-cache", key);
                var previous = JsonSerializer.Deserialize<AiSkillReview>(await File.ReadAllTextAsync(file, cancellation), Json);
                if (previous is null || previous.InputHash != key || previous.Model != AiSkillOptions.Model || previous.Version != ZaiSkillExtractor.Version)
                    return Result("unavailable", "invalid-cache", key);
                if (previous.Status is "candidates" or "no-skills" or "invalid-response" ||
                    DateOnly.FromDateTime(previous.CheckedAt.UtcDateTime) == DateOnly.FromDateTime(now.UtcDateTime)) return previous;
            }
            var pauseFile = Path.Combine(options.CacheDirectory, "pause-until.txt");
            if (File.Exists(pauseFile) && DateTimeOffset.TryParse(await File.ReadAllTextAsync(pauseFile, cancellation), out var paused) && now < paused)
                return Result("skipped", "provider-paused", key);
            var day = Path.Combine(options.CacheDirectory, now.UtcDateTime.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(day);
            if (Directory.EnumerateFiles(day, "*.attempt").Take(options.MaxDailyCalls).Count() >= options.MaxDailyCalls)
                return Result("skipped", "daily-budget-exhausted", key);
            var attempt = Path.Combine(day, key + ".attempt");
            if (File.Exists(attempt)) return Result("skipped", "attempt-already-recorded", key);
            // Reserve quota durably BEFORE the network call. Replay after a
            // crash cannot repeat a request whose outcome is unknown today.
            using (var receipt = new FileStream(attempt, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                receipt.Flush(flushToDisk: true);
            var extraction = await extractor.ExtractAsync(message.Title, message.Description, dictionary, cancellation);
            var review = Result(extraction.Status, extraction.Issue, key, extraction.Skills);
            await WriteAtomicAsync(file, JsonSerializer.Serialize(review, Json), cancellation);
            if (extraction.Issue is "provider-auth" or "provider-rate-limit")
                await WriteAtomicAsync(pauseFile, now.AddMinutes(extraction.Issue == "provider-auth" ? 1440 : 5).ToString("O"), cancellation);
            logger.LogInformation("AI skill pilot {Status}, issue {Issue}; candidates {Count}. Canonical skills unchanged.",
                review.Status, review.Issue ?? "none", review.Skills.Length);
            return review;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning("AI skill pilot storage unavailable. Canonical skills unchanged.");
            return Result("unavailable", "pilot-storage", key);
        }
    }

    private async Task<FileStream?> AcquireAsync(CancellationToken cancellation)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            cancellation.ThrowIfCancellationRequested();
            try { return new FileStream(Path.Combine(options.CacheDirectory, ".gate"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { await Task.Delay(100, cancellation); }
        }
        return null;
    }

    private static async Task WriteAtomicAsync(string destination, string value, CancellationToken cancellation)
    {
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, value, cancellation);
            File.Move(temporary, destination, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
