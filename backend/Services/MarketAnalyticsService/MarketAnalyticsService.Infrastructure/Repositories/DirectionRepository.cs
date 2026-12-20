using MarketAnalyticsService.Application.Interfaces;
using MarketAnalyticsService.Domain.Models;
using Dapper;
using Npgsql;

namespace MarketAnalyticsService.Infrastructure.Repositories;

public sealed class DirectionRepository(NpgsqlDataSource database) : IDirectionRepository
{
    public async Task AddDirections(List<Direction> directions, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var sql = """
                  INSERT INTO dictionary.directions (id, name)
                  VALUES (@Id, @Name)
                  ON CONFLICT (id) DO UPDATE SET name=EXCLUDED.name
                  """;
        
        var command = new CommandDefinition(
            sql,
            directions,
            transaction: transaction,
            cancellationToken: cancellationToken);
        
        await connection.ExecuteAsync(command);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<Direction?> GetDirection(long id, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);

        var sql = """
                  SELECT
                  id AS Id,
                  name AS Name
                  FROM dictionary.directions
                  WHERE id = @Id
                  """;

        var command = new CommandDefinition(
            sql,
            new { Id = id },
            cancellationToken: cancellationToken);
        
        return await connection.QuerySingleOrDefaultAsync<Direction>(command);
    }

    public async Task DeleteDirections(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);

        var sql = """
                  DELETE FROM dictionary.directions
                  """;
        
        var command = new CommandDefinition(
            sql,
            cancellationToken: cancellationToken);
        
        await connection.ExecuteAsync(command);
    }
}