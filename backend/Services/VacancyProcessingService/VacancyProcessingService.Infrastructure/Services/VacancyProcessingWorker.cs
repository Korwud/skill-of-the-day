using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Domain.Messages;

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
            
            await producer.PublishAsync(
                processedMessage,
                stoppingToken);
            
            consumer.Commit();
        }
    }
}
