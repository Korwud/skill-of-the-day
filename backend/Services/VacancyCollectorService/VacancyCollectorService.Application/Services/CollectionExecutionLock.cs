namespace VacancyCollectorService.Application.Services;

public class CollectionExecutionLock
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public bool TryAcquire() => _semaphore.Wait(0);

    public void Release() => _semaphore.Release();
}