using FluentMigrator;

namespace VacancyService.Infrastructure.Migrations;

[Migration(20261220151000)]
public sealed class ResolvedSkillLinks : Migration
{
    public override void Up() => Execute.Sql("""
        ALTER TABLE vacancy.vacancies ADD COLUMN skills_resolved boolean NOT NULL DEFAULT false;
        """);

    public override void Down() => throw new NotSupportedException("Use a forward migration to preserve skill links.");
}
