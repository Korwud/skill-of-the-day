using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Core.Configurations;

public static class DependencyInjection
{
    public static IServiceCollection AddSharedInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = GetPostgresConnectionString(configuration);
        
        services.AddSingleton(new PostgresConnectionFactory(connectionString));
        
        return services;
    }

    public static string GetPostgresConnectionString(IConfiguration configuration)
    {
        var connection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found."));
        if (configuration["Database:Password"] is { Length: > 0 } password) connection.Password = password;
        return connection.ConnectionString;
    }
}
