using Core.Configurations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VacancyService.Application.Interfaces;
using VacancyService.Infrastructure.Kafka;
using VacancyService.Infrastructure.Repositories;
using FluentMigrator.Runner;
using Npgsql;
using VacancyService.Infrastructure.Migrations;
using VacancyService.Infrastructure.Clients;

namespace VacancyService.Infrastructure.Configurations;

public static class DependencyInjection
{
    public static IServiceCollection AddVacancyInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSharedInfrastructure(configuration);

        var connection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("DefaultConnection"));
        if (configuration["Database:Password"] is { Length: > 0 } password) connection.Password = password;
        services.AddSingleton(NpgsqlDataSource.Create(connection.ConnectionString));
        services.AddScoped<IVacancyIngestionRepository, VacancyIngestionRepository>();
        services.AddScoped<CollectionProgressRepository>();
        services.AddScoped<IVacancyReviewRepository, VacancyReviewRepository>();
        var address = configuration["Skills:Address"] ?? "http://skill-service:8080/";
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException("Skills:Address must be an HTTP(S) URL without credentials, query or fragment.");
        services.AddHttpClient<IVacancySkillResolver, HttpVacancySkillResolver>(client =>
        {
            client.BaseAddress = new Uri(address.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(5);
            client.MaxResponseContentBufferSize = 1_000_000;
        });
        services.AddFluentMigratorCore().ConfigureRunner(runner => runner.AddPostgres()
            .WithGlobalConnectionString(connection.ConnectionString)
            .ScanIn(typeof(InitialCreateVacancyScheme).Assembly).For.Migrations());

        services.AddScoped<Application.Services.VacancyManager>();

        services.AddScoped<IVacancyRepository, VacancyRepository>();
        services.AddScoped<IVacancySnapshotRepository, VacancySnapshotRepository>();
        services.AddScoped<IVacancySkillRepository, VacancySkillRepository>();
        
        if (configuration.GetValue("Kafka:Enabled", true)) services.AddHostedService<VacancyConsumer>();

        return services;
    }
}
