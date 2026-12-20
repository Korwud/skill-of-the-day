using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VacancyCollectorService.Application.Exceptions;
using VacancyCollectorService.Application.Interfaces;
using VacancyCollectorService.Application.Options;

namespace VacancyCollectorService.Infrastructure.BackgroundServices;

public class VacancyCollectionBackgroundService(
    IServiceScopeFactory scopeFactory,
    CollectorOptions options,
    ILogger<VacancyCollectionBackgroundService> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        if (!options.ScheduledCollection)
        {
            logger.LogInformation("Автоматический сбор отключён. Ручной запуск доступен через API.");
            return;
        }
        logger.LogInformation(
            "Фоновый сбор вакансий запущен. Интервал: {IntervalDays} дней.",
            options.IntervalDays);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();

                var collectionService = scope.ServiceProvider
                    .GetRequiredService<IVacancyCollectionService>();

                await collectionService.CollectAsync(cancellationToken);
            }
            catch (CollectionAlreadyRunningException)
            {
                logger.LogWarning(
                    "Сбор уже выполняется. Повторная попытка через минуту.");

                await Task.Delay(
                    TimeSpan.FromMinutes(1),
                    cancellationToken);

                continue;
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception,
                    "Ошибка фонового сбора вакансий.");
            }

            try
            {
                logger.LogInformation(
                    "Следующий автоматический сбор через {IntervalDays} дней.",
                    options.IntervalDays);

                await Task.Delay(
                    TimeSpan.FromDays(options.IntervalDays),
                    cancellationToken);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }

        logger.LogInformation("Фоновый сбор вакансий остановлен.");
    }
}
