using VacancyProcessingService.Domain.Messages;

namespace VacancyProcessingService.Application.Interfaces;

public interface IVacancyProducer
{
    Task PublishAsync(VacancyProcessedMessage message, CancellationToken cancellationToken);
}