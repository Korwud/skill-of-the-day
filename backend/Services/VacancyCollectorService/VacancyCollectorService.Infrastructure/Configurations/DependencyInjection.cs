using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VacancyCollectorService.Application.Interfaces;
using VacancyCollectorService.Application.Options;
using VacancyCollectorService.Application.Services;
using VacancyCollectorService.Infrastructure.BackgroundServices;
using VacancyCollectorService.Infrastructure.Clients;
using VacancyCollectorService.Infrastructure.Kafka;
using FluentMigrator.Runner;
using Npgsql;
using VacancyCollectorService.Infrastructure.Migrations;

namespace VacancyCollectorService.Infrastructure.Configurations;

public static class DependencyInjection
{
    public static IServiceCollection AddCollectorInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // HhOptions
        services.Configure<HhOptions>(configuration.GetSection(HhOptions.SectionName));

        var hhOptions = configuration
            .GetSection(HhOptions.SectionName)
            .Get<HhOptions>() ?? new HhOptions();

        services.AddHttpClient<IVacancyClient, VacancyClient>(client =>
        {
            client.BaseAddress = new Uri(hhOptions.BaseUrl);

            client.DefaultRequestHeaders.Add("HH-User-Agent", hhOptions.UserAgent);

            client.DefaultRequestHeaders.UserAgent.ParseAdd(hhOptions.UserAgent);

            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");

            if (!string.IsNullOrWhiteSpace(hhOptions.Authorization))
            {
                client.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", hhOptions.Authorization);
            }
        });
        
        // KafkaOptions
        services.AddOptions<KafkaOptions>()
            .Bind(configuration.GetSection(KafkaOptions.SectionName))
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.BootstrapServers),
                "Kafka BootstrapServers не задан.")
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.RawTopic),
                "Kafka RawTopic не задан.")
            .ValidateOnStart();
        
        services.AddSingleton<IProducer<string, string>>(serviceProvider =>
        {
            var options = serviceProvider
                .GetRequiredService<IOptions<KafkaOptions>>()
                .Value;

            var producerConfig = new ProducerConfig
            {
                BootstrapServers = options.BootstrapServers,
                ClientId = options.ClientId,

                Acks = Acks.All,
                EnableIdempotence = true,
                MessageTimeoutMs = 120000
            };

            return new ProducerBuilder<string, string>(producerConfig).Build();
        });

        services.AddSingleton<IVacancyProducer>(serviceProvider =>
        {
            var options = serviceProvider
                .GetRequiredService<IOptions<KafkaOptions>>()
                .Value;

            return new VacancyProducer(
                serviceProvider.GetRequiredService<IProducer<string, string>>(),
                options.RawTopic,
                serviceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<VacancyProducer>>());
        });
        
        // CollectorOptions
        var collectorOptions = configuration
            .GetSection(CollectorOptions.SectionName)
            .Get<CollectorOptions>() ?? new CollectorOptions();

        services.AddSingleton(collectorOptions);
        if (collectorOptions.IntervalDays is < 1 or > 365 || collectorOptions.RetryMinutes is < 1 or > 1440 ||
            collectorOptions.PollSeconds is < 1 or > 300 || collectorOptions.ProcessingTimeoutMinutes is < 1 or > 1440 ||
            collectorOptions.CollectionTimeoutMinutes is < 1 or > 1440 || collectorOptions.Professions.Length == 0 ||
            collectorOptions.Professions.Any(value => value is not ("Системный аналитик" or "C# разработчик" or "Тестировщик" or "analyst" or "csharp" or "qa")))
            throw new InvalidOperationException("Invalid collection schedule options.");
        if (collectorOptions.Professions.Select(CollectionCoordinator.DirectionFor).Distinct().Count() != collectorOptions.Professions.Length)
            throw new InvalidOperationException("Collection directions must be unique, including aliases.");
        var connection = Core.Configurations.DependencyInjection.GetPostgresConnectionString(configuration);
        services.AddSingleton(NpgsqlDataSource.Create(connection));
        services.AddFluentMigratorCore().ConfigureRunner(runner => runner.AddPostgres().WithGlobalConnectionString(connection)
            .ScanIn(typeof(CollectionHistory).Assembly).For.Migrations());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<CollectionStore>();
        services.AddScoped<CollectionCoordinator>();
        var vacancyAddress = configuration["Vacancies:Address"] ?? "http://vacancy-service:8080/";
        if (!Uri.TryCreate(vacancyAddress, UriKind.Absolute, out var vacancyUri) || vacancyUri.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(vacancyUri.UserInfo) || !string.IsNullOrEmpty(vacancyUri.Query) || !string.IsNullOrEmpty(vacancyUri.Fragment))
            throw new InvalidOperationException("Vacancies:Address must be an HTTP(S) URL.");
        services.AddHttpClient<ICollectionProgressClient, CollectionProgressClient>(client => {
            client.BaseAddress = new Uri(vacancyAddress.TrimEnd('/') + "/"); client.Timeout = TimeSpan.FromSeconds(5);
            client.MaxResponseContentBufferSize = 100000;
        });
        
        // CollectionServices
        services.AddSingleton<CollectionExecutionLock>();

        services.AddScoped<IVacancyCollectionService, VacancyCollectionService>();
        
        services.AddHostedService<VacancyCollectionBackgroundService>();

        return services;
    }
}
