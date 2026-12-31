using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Infrastructure.Clients;
using VacancyProcessingService.Infrastructure.Services;

namespace VacancyProcessingService.Infrastructure.Configurations;

public static class AiSkillRegistration
{
    public static IServiceCollection AddAiSkillPilot(this IServiceCollection services, IConfiguration configuration)
    {
        var options = new AiSkillOptions();
        configuration.GetSection("AiSkills").Bind(options);
        options.Validate();
        services.AddSingleton(options);
        services.AddSingleton(TimeProvider.System);
        services.AddHttpClient("ai-skills", client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RedactLoggedHeaders(["Authorization"]);
        services.AddTransient<IAiSkillExtractor>(provider => new ZaiSkillExtractor(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient("ai-skills"), options));
        services.AddTransient<AiSkillPilot>();
        return services;
    }
}
