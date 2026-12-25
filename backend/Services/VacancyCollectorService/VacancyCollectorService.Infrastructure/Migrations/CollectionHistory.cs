using FluentMigrator;

namespace VacancyCollectorService.Infrastructure.Migrations;

[Migration(20261225180000)]
public sealed class CollectionHistory : Migration
{
    public override void Up() => Execute.Sql("""
        CREATE SCHEMA IF NOT EXISTS collector;
        CREATE TABLE collector.runs (
          id uuid PRIMARY KEY, trigger text NOT NULL CHECK(trigger IN ('scheduled','manual')),
          status text NOT NULL CHECK(status IN ('queued','collecting','processing','succeeded','failed','interrupted')),
          requested_by uuid, created_at timestamptz NOT NULL, started_at timestamptz,
          updated_at timestamptz NOT NULL, finished_at timestamptz,
          published integer, total_found integer, skipped integer, failed integer, error text
        );
        CREATE UNIQUE INDEX ix_collector_one_active ON collector.runs ((true))
          WHERE status IN ('queued','collecting','processing');
        CREATE INDEX ix_collector_runs_date ON collector.runs(created_at DESC);
        """);
    public override void Down() => throw new NotSupportedException("Preserve collection history with a forward migration.");
}
