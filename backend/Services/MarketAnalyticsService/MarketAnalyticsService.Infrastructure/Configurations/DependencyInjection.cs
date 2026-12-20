using Core.Configurations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MarketAnalyticsService.Application.Interfaces;
using MarketAnalyticsService.Application.Services;
using MarketAnalyticsService.Infrastructure.Repositories;
using FluentMigrator.Runner;
using Npgsql;
using MarketAnalyticsService.Infrastructure.Migrations;

namespace MarketAnalyticsService.Infrastructure.Configurations;

public static class DependencyInjection
{
    public static IServiceCollection AddMarketAnalysisInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSharedInfrastructure(configuration);
        var connection = Core.Configurations.DependencyInjection.GetPostgresConnectionString(configuration);
        services.AddSingleton(NpgsqlDataSource.Create(connection));
        services.AddFluentMigratorCore().ConfigureRunner(runner => runner.AddPostgres()
            .WithGlobalConnectionString(connection)
            .ScanIn(typeof(InitialCreateDictionaryScheme).Assembly).For.Migrations());
        
        services.AddScoped<DirectionService>();
        services.AddScoped<RegionService>();
        
        services.AddScoped<IDirectionRepository, DirectionRepository>();
        services.AddScoped<IRegionRepository, RegionRepository>();

        return services;
    }
}
