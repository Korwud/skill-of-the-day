using FluentMigrator.Runner;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SkillService.Application;
using SkillService.Infrastructure.Migrations;
using SkillService.Infrastructure.Kafka;

namespace SkillService.Infrastructure.Configurations;

public static class DependencyInjection
{
    public static IServiceCollection AddSkillInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connection = new NpgsqlConnectionStringBuilder(
            configuration.GetConnectionString("SkillDb")
            ?? throw new InvalidOperationException(
                "ConnectionStrings:SkillDb is required."));

        if (configuration["Database:Password"] is { Length: > 0 } password)
            connection.Password = password;

        var connectionString = connection.ConnectionString;

        services.AddSingleton(NpgsqlDataSource.Create(connectionString));

        services.AddScoped<ICatalogRepository, CatalogRepository>();
        services.AddScoped<IVacancySkillsRepository, VacancySkillsRepository>();
        services.AddScoped<IUnrecognizedTermsRepository, UnrecognizedTermsRepository>();
        if (configuration.GetValue("Kafka:Enabled", false))
            services.AddHostedService<VacancySkillsConsumer>();

        services.AddFluentMigratorCore()
            .ConfigureRunner(runner => runner
                .AddPostgres()
                .WithGlobalConnectionString(connectionString)
                .ScanIn(typeof(InitialCreateSkillScheme).Assembly)
                .For.Migrations());

        return services;
    }
}
