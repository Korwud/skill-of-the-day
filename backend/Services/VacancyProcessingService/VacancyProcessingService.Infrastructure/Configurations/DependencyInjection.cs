using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Application.Services;
using VacancyProcessingService.Infrastructure.Kafka;
using VacancyProcessingService.Infrastructure.Services;
using VacancyProcessingService.Infrastructure.Clients;

namespace VacancyProcessingService.Infrastructure.Configurations;

public static class DependencyInjection
{
    public static IServiceCollection AddProcessingInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddAiSkillPilot(configuration);
        var address = configuration["Skills:Address"] ?? "http://skill-service:8080/";
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException("Skills:Address must be an HTTP(S) base URL without credentials, query or fragment.");
        var cacheSeconds = configuration.GetValue("Skills:CacheSeconds", 60);
        if (cacheSeconds is < 0 or > 3600) throw new InvalidOperationException("Skills:CacheSeconds must be between 0 and 3600.");
        services.AddHttpClient("skills", client =>
        {
            client.BaseAddress = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(5);
            client.MaxResponseContentBufferSize = 8_000_000;
        });
        services.AddSingleton<ISkillCatalogSource>(provider => new HttpSkillCatalogSource(
            provider.GetRequiredService<IHttpClientFactory>(), TimeProvider.System, TimeSpan.FromSeconds(cacheSeconds)));
        services.AddScoped<VacancyClassification>();

        services.AddOptions<KafkaOptions>()
            .Bind(configuration.GetSection(KafkaOptions.SectionName))
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.BootstrapServers),
                "Kafka BootstrapServers не задан.")
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.GroupId),
                "Kafka GroupId не задан.")
            .ValidateOnStart();

        services.AddScoped<IVacancyProcessor, VacancyProcessor>();

        services.AddSingleton<IConsumer<string, string>>(serviceProvider =>
        {
            var options = serviceProvider
                .GetRequiredService<IOptions<KafkaOptions>>()
                .Value;

            var config = new ConsumerConfig
            {
                BootstrapServers = options.BootstrapServers,
                GroupId = options.GroupId,
                ClientId = options.ClientId,

                AutoOffsetReset = AutoOffsetReset.Earliest,
                EnableAutoCommit = false,
                EnableAutoOffsetStore = false
            };

            var consumer = new ConsumerBuilder<string, string>(config)
                .Build();

            consumer.Subscribe(options.RawTopic);

            return consumer;
        });

        services.AddSingleton<IProducer<string, string>>(serviceProvider =>
        {
            var options = serviceProvider
                .GetRequiredService<IOptions<KafkaOptions>>()
                .Value;

            var config = new ProducerConfig
            {
                BootstrapServers = options.BootstrapServers,
                ClientId = options.ClientId,
                Acks = Acks.All,
                EnableIdempotence = true
            };

            return new ProducerBuilder<string, string>(config).Build();
        });

        services.AddSingleton<IVacancyConsumer, VacancyConsumer>();

        services.AddSingleton<IVacancyProducer>(serviceProvider =>
        {
            var options = serviceProvider
                .GetRequiredService<IOptions<KafkaOptions>>()
                .Value;

            return new VacancyProducer(
                serviceProvider.GetRequiredService<IProducer<string, string>>(),
                options.ProcessedTopic,
                serviceProvider.GetRequiredService<
                    Microsoft.Extensions.Logging.ILogger<VacancyProducer>>());
        });
        
        services.AddHostedService<VacancyProcessingWorker>();

        return services;
    }
}
