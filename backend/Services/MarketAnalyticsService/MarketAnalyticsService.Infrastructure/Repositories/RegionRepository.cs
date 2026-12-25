using MarketAnalyticsService.Application.Interfaces;
using MarketAnalyticsService.Domain.Models;
using Dapper;
using Npgsql;
using System.Text.Json;
using System.Data;
using MarketAnalyticsService.Domain;

namespace MarketAnalyticsService.Infrastructure.Repositories;

public sealed class RegionRepository(NpgsqlDataSource database) : IRegionRepository
{
    public async Task AddRegions(List<Region> regions, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition("SELECT id FROM dictionary.region_catalog_state WHERE id=1 FOR UPDATE", transaction: transaction, cancellationToken: cancellationToken));

        var sql = """
                  INSERT INTO dictionary.regions (id,name,parent_id,ancestors,path)
                  VALUES (@Id,@Name,@ParentId,@Ancestors,@Path)
                  ON CONFLICT (id) DO UPDATE SET name=EXCLUDED.name,parent_id=EXCLUDED.parent_id,
                    ancestors=EXCLUDED.ancestors,path=EXCLUDED.path
                  """;
        
        var command = new CommandDefinition(
            sql,
            regions,
            transaction: transaction,
            cancellationToken: cancellationToken);
        
        await connection.ExecuteAsync(command);
        await connection.ExecuteAsync(new CommandDefinition("UPDATE dictionary.region_catalog_state SET version=version+1,hierarchy_ready=true WHERE id=1", transaction: transaction, cancellationToken: cancellationToken));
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

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var sql = """
                  SELECT id FROM dictionary.region_catalog_state WHERE id=1 FOR UPDATE;
                  DELETE FROM dictionary.regions;
                  UPDATE dictionary.region_catalog_state SET version=version+1,hierarchy_ready=false WHERE id=1;
                  """;
        
        var command = new CommandDefinition(
            sql,
            transaction: transaction, cancellationToken: cancellationToken);
        
        await connection.ExecuteAsync(command);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<RegionCatalog> CatalogAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        var json = await connection.QuerySingleAsync<string?>(new CommandDefinition("""
            SELECT CASE WHEN hierarchy_ready THEN jsonb_build_object('schemaVersion',1,'version',version,
              'regions',(SELECT COALESCE(jsonb_agg(jsonb_build_object('id',id::text,'name',name,
                'parentId',parent_id::text,'ancestors',ARRAY(SELECT x::text FROM unnest(ancestors) x),'path',path)
                ORDER BY name,id),'[]'::jsonb) FROM dictionary.regions))::text ELSE NULL END
            FROM dictionary.region_catalog_state WHERE id=1
            """, cancellationToken: cancellationToken));
        return json is null ? throw new RegionCatalogUnavailableException() : JsonSerializer.Deserialize<RegionCatalog>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    public async Task<RegionResolution> ResolveAsync(string[] regions, CancellationToken cancellationToken)
    {
        if (!RegionSelections.Valid(regions)) throw new ArgumentException("Некорректный выбор регионов.");
        var ids = regions.Select(RegionSelections.Id).OfType<long>().Distinct().ToArray();
        var names = regions.Where(value => RegionSelections.Id(value) is null && value != RegionSelections.Remote).Distinct(StringComparer.Ordinal).ToArray();
        await using var connection = await database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var state = await connection.QuerySingleAsync<(long Version, bool Ready)>(new CommandDefinition(
            "SELECT version,hierarchy_ready FROM dictionary.region_catalog_state WHERE id=1", transaction: transaction, cancellationToken: cancellationToken));
        if (!state.Ready) throw new RegionCatalogUnavailableException();
        var matched = (await connection.QueryAsync<Region>(new CommandDefinition("""
            SELECT id AS Id,name AS Name FROM dictionary.regions WHERE id=ANY(@Ids) OR name=ANY(@Names)
            """, new { Ids = ids, Names = names }, transaction, cancellationToken: cancellationToken))).ToArray();
        var roots = matched.Select(region => region.Id).ToArray();
        var expanded = (await connection.QueryAsync<long>(new CommandDefinition("""
            SELECT id FROM dictionary.regions WHERE id=ANY(@Roots) OR ancestors && @Roots
            """, new { Roots = roots }, transaction, cancellationToken: cancellationToken))).ToArray();
        // Old snapshots without area IDs can match a name only when every place with
        // that name belongs to the selected scope. Equal city names cannot widen it.
        var fallbackNames = await connection.QueryAsync<string>(new CommandDefinition("""
            SELECT name FROM dictionary.regions GROUP BY name HAVING bool_and(id=ANY(@Expanded))
            """, new { Expanded = expanded }, transaction, cancellationToken: cancellationToken));
        var invalid = regions.Where(value => value != RegionSelections.Remote &&
            (RegionSelections.Id(value) is { } id ? !matched.Any(region => region.Id == id) : !matched.Any(region => region.Name == value))).Distinct().ToArray();
        await transaction.CommitAsync(cancellationToken);
        return new(1, state.Version, expanded.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray(),
            fallbackNames.Concat(names.Except(invalid)).Distinct(StringComparer.Ordinal).ToArray(), invalid);
    }
}
