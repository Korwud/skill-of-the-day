using VacancyProcessingService.Domain.Messages;

namespace VacancyProcessingService.Application.Interfaces;

public interface IVacancyConsumer
{
    VacancyRawMessage? Consume(CancellationToken cancellationToken);

    void Commit();
}