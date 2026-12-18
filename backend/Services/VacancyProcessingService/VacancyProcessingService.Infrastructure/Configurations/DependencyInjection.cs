using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VacancyProcessingService.Application.Interfaces;
using VacancyProcessingService.Application.Services;
using VacancyProcessingService.Infrastructure.Kafka;
using VacancyProcessingService.Infrastructure.Services;

namespace VacancyProcessingService.Infrastructure.Configurations;

public static class DependencyInjection
{
    public static IServiceCollection AddProcessingInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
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
