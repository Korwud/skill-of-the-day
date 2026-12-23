using FluentMigrator;

namespace VacancyService.Infrastructure.Migrations;

[Migration(20261223170000)]
public sealed class VacancyReviews : Migration
{
    public override void Up() => Execute.Sql("""
        CREATE TABLE vacancy.review_state (
          external_id varchar(255) PRIMARY KEY,
          needs_review boolean NOT NULL,
          excluded boolean NOT NULL,
          revision bigint NOT NULL CHECK (revision > 0),
          updated_at timestamptz NOT NULL,
          updated_by uuid NOT NULL
        );
        CREATE TABLE vacancy.review_events (
          id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
          external_id varchar(255) NOT NULL REFERENCES vacancy.review_state(external_id),
          actor_id uuid NOT NULL,
          needs_review boolean NOT NULL,
          excluded boolean NOT NULL,
          revision bigint NOT NULL,
          reviewed_at timestamptz NOT NULL,
          UNIQUE(external_id, revision)
        );
        """);

    public override void Down() => throw new NotSupportedException("Use a forward migration to preserve vacancy review history.");
}
