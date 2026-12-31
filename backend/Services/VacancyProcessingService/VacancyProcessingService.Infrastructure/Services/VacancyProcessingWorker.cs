using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Domain.Messages;
using VacancyProcessingService.Application.Services;

namespace VacancyProcessingService.Infrastructure.Services;

public class VacancyProcessingWorker(
    IVacancyConsumer consumer,
    IVacancyProducer producer,
    IServiceScopeFactory scopeFactory,
    ILogger<VacancyProcessingWorker> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("VacancyProcessingWorker запущен.");

        while (!stoppingToken.IsCancellationRequested)
        {
            var rawMessage = consumer.Consume(stoppingToken);

            if (rawMessage is null)
                continue;

            using var scope = scopeFactory.CreateScope();

            var processor = scope.ServiceProvider.GetRequiredService<IVacancyProcessor>();

            VacancyProcessedMessage processedMessage;

            try
            {
                processedMessage = processor.Process(rawMessage);
            }
            catch (JsonException exception)
            {
                logger.LogError(
                    exception,
                    "Не удалось разобрать вакансию {VacancyId}. Сообщение будет пропущено.",
                    rawMessage.VacancyId);

                consumer.Commit();
                continue;
            }
            catch (ArgumentException exception)
            {
                logger.LogError(
                    exception,
                    "Некорректные данные вакансии {VacancyId}. Сообщение будет пропущено.",
                    rawMessage.VacancyId);

                consumer.Commit();
                continue;
            }

            var classification = scope.ServiceProvider.GetRequiredService<VacancyClassification>();
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await classification.ApplyAsync(processedMessage, stoppingToken);
                    break;
                }
                catch (SkillCatalogUnavailableException exception) when (attempt < 3)
                {
                    logger.LogWarning("{Reason} Попытка {Attempt}; сообщение не подтверждено.", exception.Message, attempt + 1);
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }
                // A prolonged outage stops this worker without a commit. Docker restarts it;
                // Kafka redelivers the message. No empty classification replaces unavailable data.
            }

            var aiOptions = scope.ServiceProvider.GetRequiredService<Configurations.AiSkillOptions>();
            if (aiOptions.Enabled && processedMessage.Type == "vacancy" && processedMessage.KeySkills.Count == 0)
            {
                try
                {
                    var dictionary = await scope.ServiceProvider.GetRequiredService<ISkillCatalogSource>().GetAsync(stoppingToken);
                    await scope.ServiceProvider.GetRequiredService<AiSkillPilot>().ReviewAsync(processedMessage, dictionary, stoppingToken);
                }
                catch (SkillCatalogUnavailableException)
                { logger.LogWarning("AI skill pilot skipped: catalogue unavailable. Canonical classification already completed."); }
            }
            
            await producer.PublishAsync(
                processedMessage,
                stoppingToken);
            
            consumer.Commit();
        }
    }
}
