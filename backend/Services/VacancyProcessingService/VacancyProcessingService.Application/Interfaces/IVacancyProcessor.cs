using VacancyProcessingService.Domain.Messages;

namespace VacancyProcessingService.Application.Interfaces;

public interface IVacancyProcessor
{
    VacancyProcessedMessage Process(VacancyRawMessage message);
}