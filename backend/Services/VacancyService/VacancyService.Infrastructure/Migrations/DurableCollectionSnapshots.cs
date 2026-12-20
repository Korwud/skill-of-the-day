using FluentMigrator;

namespace VacancyService.Infrastructure.Migrations;

[Migration(20261220120000)]
public sealed class DurableCollectionSnapshots : Migration
{
    public override void Up()
    {
        Execute.Sql("""
            ALTER TABLE vacancy.vacancy_snapshots
              ADD COLUMN external_id uuid,
              ADD COLUMN direction text,
              ADD COLUMN expected_count integer CHECK (expected_count BETWEEN 0 AND 10000);
            CREATE UNIQUE INDEX uq_collection_snapshot ON vacancy.vacancy_snapshots(external_id, direction);
            ALTER TABLE vacancy.vacancies ADD COLUMN payload jsonb;
            ALTER TABLE vacancy.vacancies ALTER COLUMN direction_id DROP NOT NULL;
            ALTER TABLE vacancy.vacancies ALTER COLUMN region_id DROP NOT NULL,
              ALTER COLUMN employer DROP NOT NULL, ALTER COLUMN work_format DROP NOT NULL,
              ALTER COLUMN experience DROP NOT NULL, ALTER COLUMN published_at DROP NOT NULL,
              ALTER COLUMN description DROP NOT NULL;
            CREATE UNIQUE INDEX uq_snapshot_vacancy ON vacancy.vacancies(snapshot_id, external_id) WHERE payload IS NOT NULL;
            """);
    }

    public override void Down()
    {
        Execute.Sql("""
            DROP INDEX vacancy.uq_snapshot_vacancy;
            DROP INDEX vacancy.uq_collection_snapshot;
            ALTER TABLE vacancy.vacancies DROP COLUMN payload;
            ALTER TABLE vacancy.vacancy_snapshots DROP COLUMN external_id, DROP COLUMN direction, DROP COLUMN expected_count;
            """);
    }
}
