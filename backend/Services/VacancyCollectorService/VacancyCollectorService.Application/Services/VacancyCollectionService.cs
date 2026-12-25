using Microsoft.Extensions.Logging;
using VacancyCollectorService.Application.Exceptions;
using VacancyCollectorService.Application.Interfaces;
using VacancyCollectorService.Application.Models;
using VacancyCollectorService.Application.Options;
using VacancyCollectorService.Domain.Messages;

namespace VacancyCollectorService.Application.Services;

public class VacancyCollectionService(
    IVacancyClient vacancyClient,
    IVacancyProducer vacancyProducer,
    CollectorOptions options,
    ILogger<VacancyCollectionService> logger,
    CollectionExecutionLock executionLock
) : IVacancyCollectionService
{
    public async Task<CollectionResult> CollectAsync(CancellationToken cancellationToken, Guid? snapshotId = null)
    {
        if (!executionLock.TryAcquire())
            throw new CollectionAlreadyRunningException();

        try
        {
            ValidateOptions();

            var result = new CollectionResult();

            var snapshot = snapshotId ?? Guid.NewGuid();
            var collectedAt = DateTime.UtcNow;

            logger.LogInformation("Начало сбора вакансий.");

            foreach (var profession in options.Professions)
            {
                cancellationToken.ThrowIfCancellationRequested();

                logger.LogInformation(
                    "Начинаем сбор вакансий по направлению: {Profession}",
                    profession);

                var publishedBefore = result.Published;
                var failedBefore = result.Failed;
                await CollectProfessionAsync(
                    profession,
                    result,
                    snapshot,
                    collectedAt,
                    cancellationToken);

                // Only a successful pass seals the slice. Failed detail downloads leave it
                // incomplete; the reader continues serving the previous complete snapshot.
                if (result.Failed == failedBefore)
                    await vacancyProducer.ProduceAsync(new VacancyRawMessage
                    {
                        Type = "snapshot-completed", Snapshot = snapshot, Direction = profession,
                        CollectedAt = collectedAt, ExpectedVacancies = result.Published - publishedBefore
                    }, cancellationToken);
            }

            logger.LogInformation(
                "Сбор завершён. Найдено: {TotalFound}, опубликовано: {Published}, пропущено: {Skipped}, ошибок: {Failed}",
                result.TotalFound,
                result.Published,
                result.Skipped,
                result.Failed);

            return result;
        }
        finally
        {
            executionLock.Release();
        }
    }

    private async Task CollectProfessionAsync(string profession, CollectionResult result, Guid snapshot, DateTime collectedAt, CancellationToken cancellationToken)
    {
        var queryParams = new Dictionary<string, string?>
        {
            ["text"] = profession,
            ["search_field"] = "name",
            ["per_page"] = options.PageSize.ToString()
        };

        var page = 0;
        var totalFound = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            queryParams["page"] = page.ToString();

            var response = await vacancyClient.FetchGeneralVacancies(profession, queryParams, cancellationToken);

            if (page == 0)
            {
                totalFound = response.Data.Found;
                result.TotalFound += totalFound;

                logger.LogInformation(
                    "По направлению {Profession} найдено вакансий: {TotalFound}",
                    profession,
                    totalFound);
            }

            var vacancies = response.Data.Items?.ToList();

            if (vacancies is null || vacancies.Count == 0)
            {
                if (page * options.PageSize < totalFound) result.Failed++;
                break;
            }

            if (vacancies.Count != response.RawVacancies.Count)
                throw new InvalidOperationException(
                    "Количество десериализованных вакансий не совпадает с количеством исходных JSON.");

            logger.LogInformation(
                "Направление {Profession}: страница {Page}, получено {Count} вакансий",
                profession,
                page,
                vacancies.Count);

            var messages = new List<VacancyRawMessage>();

            for (var i = 0; i < vacancies.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var vacancy = vacancies[i];
                var vacancyJson = response.RawVacancies[i];

                if (!long.TryParse(vacancy.ExternalId, out var vacancyId) || vacancyId <= 0)
                {
                    result.Skipped++;
                    result.Failed++;
                    continue;
                }
                if (!seen.Add(vacancy.ExternalId))
                {
                    result.Skipped++;
                    continue;
                }

                try
                {
                    var detailsJson = await vacancyClient.FetchVacancyDetails(
                        vacancyId,
                        cancellationToken);

                    if (detailsJson is null)
                    {
                        result.Skipped++;
                        result.Failed++;
                        continue;
                    }

                    messages.Add(new VacancyRawMessage
                    {
                        Snapshot = snapshot,
                        VacancyId = vacancy.ExternalId,
                        Direction = profession,
                        CollectedAt = collectedAt,
                        Source = "hh.ru",
                        VacancyJson = vacancyJson,
                        DetailsJson = detailsJson
                    });
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    result.Failed++;

                    logger.LogError(
                        exception,
                        "Ошибка получения подробностей вакансии {VacancyId}",
                        vacancyId);
                }
            }

            await PublishBatchAsync(messages, result, cancellationToken);

            page++;

            if (page * options.PageSize >= totalFound)
                break;
        }
    }

    private async Task PublishBatchAsync(IEnumerable<VacancyRawMessage> messages, CollectionResult result, CancellationToken cancellationToken)
    {
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = options.MaxParallelKafkaMessages,
            CancellationToken = cancellationToken
        };

        var published = 0;

        await Parallel.ForEachAsync(
            messages,
            parallelOptions,
            async (message, token) =>
            {
                await vacancyProducer.ProduceAsync(message, token);
                Interlocked.Increment(ref published);
            });

        result.Published += published;
    }

    private void ValidateOptions()
    {
        if (options.PageSize <= 0)
            throw new InvalidOperationException(
                "Collector PageSize должен быть больше нуля.");

        if (options.MaxParallelKafkaMessages <= 0)
            throw new InvalidOperationException(
                "Collector MaxParallelKafkaMessages должен быть больше нуля.");

        if (options.Professions is not { Length: > 0 } || options.Professions.Any(string.IsNullOrWhiteSpace) ||
            options.Professions.Select(value => value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Professions.Length)
            throw new InvalidOperationException(
                "Укажите непустые уникальные направления сбора вакансий.");

        if (options.IntervalDays <= 0)
            throw new InvalidOperationException(
                "Collector IntervalDays должен быть больше нуля.");
    }
}
