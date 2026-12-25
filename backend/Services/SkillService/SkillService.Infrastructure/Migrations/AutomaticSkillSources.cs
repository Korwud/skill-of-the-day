using FluentMigrator;

namespace SkillService.Infrastructure.Migrations;

[Migration(20261225190000)]
public sealed class AutomaticSkillSources : Migration
{
    public override void Up() => Execute.Sql("""
        CREATE TABLE skill.automatic_skill_sources (
            skill_id bigint PRIMARY KEY REFERENCES skill.skills(id) ON DELETE CASCADE,
            snapshot uuid NOT NULL, direction varchar(32) NOT NULL,
            vacancy_id varchar(255) NOT NULL,
            policy varchar(64) NOT NULL DEFAULT 'hh-key-skills-auto-v2',
            created_at timestamptz NOT NULL DEFAULT now()
        );
        """);
    public override void Down() => throw new NotSupportedException("Preserve automatic skill provenance with a forward migration.");
}
