using FluentMigrator;

namespace SkillService.Infrastructure.Migrations;

[Migration(20261220150000)]
public sealed class VacancySkillIngestion : Migration
{
    public override void Up() => Execute.Sql("""
        CREATE TABLE skill.vacancy_ingestions (
            id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            snapshot uuid NOT NULL,
            direction varchar(32) NOT NULL CHECK (direction IN ('analyst', 'csharp', 'qa')),
            vacancy_id varchar(255) NOT NULL,
            resolution jsonb NOT NULL,
            processed_at timestamptz NOT NULL DEFAULT now(),
            UNIQUE(snapshot, direction, vacancy_id)
        );
        CREATE TABLE skill.unrecognized_terms (
            id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            normalized text NOT NULL UNIQUE,
            term varchar(255) NOT NULL,
            first_seen_at timestamptz NOT NULL DEFAULT now()
        );
        CREATE TABLE skill.unrecognized_occurrences (
            ingestion_id bigint NOT NULL REFERENCES skill.vacancy_ingestions(id) ON DELETE CASCADE,
            term_id bigint NOT NULL REFERENCES skill.unrecognized_terms(id),
            PRIMARY KEY(ingestion_id, term_id)
        );
        CREATE INDEX ix_unrecognized_occurrences_term ON skill.unrecognized_occurrences(term_id);
        """);

    public override void Down() => throw new NotSupportedException("Use a forward migration to preserve ingestion history.");
}
