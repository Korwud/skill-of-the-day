using FluentMigrator;

namespace SkillService.Infrastructure.Migrations;

[Migration(20261223150000)]
public sealed class UnrecognizedTermReviews : Migration
{
    public override void Up() => Execute.Sql("""
        ALTER TABLE skill.unrecognized_terms
          ADD COLUMN status varchar(16) NOT NULL DEFAULT 'pending'
            CHECK (status IN ('pending', 'linked', 'created', 'rejected')),
          ADD COLUMN revision bigint NOT NULL DEFAULT 0 CHECK (revision >= 0),
          ADD COLUMN skill_id bigint REFERENCES skill.skills(id) ON DELETE SET NULL,
          ADD COLUMN reviewed_at timestamptz;
        CREATE TABLE skill.unrecognized_reviews (
            id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            term_id bigint NOT NULL REFERENCES skill.unrecognized_terms(id) ON DELETE CASCADE,
            action varchar(16) NOT NULL CHECK (action IN ('linked', 'created', 'rejected')),
            actor_id uuid NOT NULL,
            skill_code varchar(64),
            skill_name varchar(255),
            reason varchar(500),
            catalog_version bigint NOT NULL,
            revision bigint NOT NULL,
            reviewed_at timestamptz NOT NULL DEFAULT now(),
            UNIQUE(term_id, revision)
        );
        CREATE INDEX ix_unrecognized_reviews_term ON skill.unrecognized_reviews(term_id, revision DESC);
        CREATE INDEX ix_unrecognized_terms_status ON skill.unrecognized_terms(status);
        """);

    public override void Down() => throw new NotSupportedException("Use a forward migration to preserve review history.");
}
