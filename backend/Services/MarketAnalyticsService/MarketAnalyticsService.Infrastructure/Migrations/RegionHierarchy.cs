using FluentMigrator;

namespace MarketAnalyticsService.Infrastructure.Migrations;

[Migration(20261225120000)]
public sealed class RegionHierarchy : Migration
{
    public override void Up() => Execute.Sql("""
        ALTER TABLE dictionary.regions ADD COLUMN parent_id bigint,
          ADD COLUMN ancestors bigint[] NOT NULL DEFAULT '{}',
          ADD COLUMN path text[] NOT NULL DEFAULT '{}';
        CREATE INDEX ix_region_ancestors ON dictionary.regions USING gin(ancestors);
        CREATE TABLE dictionary.region_catalog_state (
          id integer PRIMARY KEY CHECK(id=1), version bigint NOT NULL, hierarchy_ready boolean NOT NULL
        );
        INSERT INTO dictionary.region_catalog_state VALUES (1,0,false);
        """);
    public override void Down() => throw new NotSupportedException("Preserve region IDs and hierarchy with a forward migration.");
}
