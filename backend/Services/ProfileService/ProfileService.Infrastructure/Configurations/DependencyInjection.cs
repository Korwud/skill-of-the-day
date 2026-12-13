using FluentMigrator.Runner;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ProfileService.Application;
using ProfileService.Infrastructure.Migrations;

namespace ProfileService.Infrastructure.Configurations;

public static class DependencyInjection
{
    public static IServiceCollection AddProfileInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("ProfileDb")
            ?? throw new InvalidOperationException("ConnectionStrings:ProfileDb is required."));

        if (configuration["Database:Password"] is { Length: > 0 } password)
            connection.Password = password;

        services.AddSingleton(NpgsqlDataSource.Create(connection.ConnectionString));
        services.AddScoped<IProfileRepository, ProfileRepository>();

        services.AddFluentMigratorCore()
            .ConfigureRunner(runner => runner
                .AddPostgres()
                .WithGlobalConnectionString(connection.ConnectionString)
                .ScanIn(typeof(InitialCreateProfileScheme).Assembly)
                .For.Migrations());

        return services;
    }
}