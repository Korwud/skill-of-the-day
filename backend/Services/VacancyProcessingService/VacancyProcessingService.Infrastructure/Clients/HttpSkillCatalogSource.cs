using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Domain.Classification;

namespace VacancyProcessingService.Infrastructure.Clients;

public sealed class HttpSkillCatalogSource(IHttpClientFactory clients, TimeProvider clock, TimeSpan cacheLifetime) : ISkillCatalogSource
{
    private readonly SemaphoreSlim refresh = new(1, 1);
    private SkillDictionary? cached;
    private DateTimeOffset expires;

    public async Task<SkillDictionary> GetAsync(CancellationToken cancellation)
    {
        // All reads use the gate so cache data and expiry are published together across threads.
        await refresh.WaitAsync(cancellation);
        try
        {
            if (cached is not null && clock.GetUtcNow() < expires) return cached;
            using var client = clients.CreateClient("skills");
            using var response = await client.GetAsync("skills/catalog", cancellation);
            response.EnsureSuccessStatusCode();
            var document = await response.Content.ReadFromJsonAsync<ClassifierCatalog>(cancellation);
            var next = new SkillDictionary(document!);
            cached = next;
            expires = clock.GetUtcNow() + cacheLifetime;
            return next;
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidDataException or
            TaskCanceledException or RegexMatchTimeoutException or ArgumentException)
        {
            cancellation.ThrowIfCancellationRequested();
            // A stale dictionary may misclassify a newly imported alias. Do not silently use it.
            throw new SkillCatalogUnavailableException("Справочник навыков недоступен или вернул некорректный ответ.", error);
        }
        finally { refresh.Release(); }
    }
}
