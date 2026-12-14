using VacancyCollectorService.Domain.Messages;

namespace VacancyCollectorService.Application.Interfaces;

public interface IVacancyProducer
{
    Task ProduceAsync(VacancyRawMessage message, CancellationToken cancellationToken);
}