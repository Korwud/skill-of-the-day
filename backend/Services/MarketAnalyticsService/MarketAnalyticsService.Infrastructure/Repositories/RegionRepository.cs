using MarketAnalyticsService.Application.Interfaces;
using MarketAnalyticsService.Domain.Models;
using Dapper;
using Npgsql;

namespace MarketAnalyticsService.Infrastructure.Repositories;

public sealed class RegionRepository(NpgsqlDataSource database) : IRegionRepository
{
    public async Task AddRegions(List<Region> regions, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var sql = """
                  INSERT INTO dictionary.regions (id, name)
                  VALUES (@Id, @Name)
                  ON CONFLICT (id) DO UPDATE SET name=EXCLUDED.name
                  """;
        
        var command = new CommandDefinition(
            sql,
            regions,
            transaction: transaction,
            cancellationToken: cancellationToken);
        
        await connection.ExecuteAsync(command);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<Region?> GetRegion(long id, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);

        var sql = """
                  SELECT
                  id AS Id,
                  name AS Name
                  FROM dictionary.regions
                  WHERE id = @Id
                  """;

        var command = new CommandDefinition(
            sql,
            new { Id = id },
            cancellationToken: cancellationToken);
        
        return await connection.QuerySingleOrDefaultAsync<Region>(command);
    }

    public async Task DeleteRegions(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);

        var sql = """
                  DELETE FROM dictionary.regions
                  """;
        
        var command = new CommandDefinition(
            sql,
            cancellationToken: cancellationToken);
        
        await connection.ExecuteAsync(command);
    }
}