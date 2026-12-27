using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Gccs.Infrastructure.Persistence.Migrations;

[DbContext(typeof(GccsDbContext))]
[Migration("20261227010000_AddReferenceRequirements")]
public sealed class AddReferenceRequirements : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE gccs.external_references
                ADD COLUMN assigned_requirements integer NOT NULL DEFAULT 0,
                ADD COLUMN accepted_requirements integer NOT NULL DEFAULT 0,
                ADD CONSTRAINT ck_external_reference_requirements CHECK (assigned_requirements BETWEEN 0 AND 31 AND accepted_requirements BETWEEN 0 AND 31 AND (accepted_requirements & assigned_requirements) = accepted_requirements AND (accepted_requirements = 0 OR (state = 'Reviewed' AND outcome IS NOT DISTINCT FROM 'Reviewed' AND due_at IS NOT NULL)) AND (assigned_requirements = 0 OR state <> 'Reviewed' OR accepted_requirements <> 0));

            CREATE FUNCTION gccs.guard_reference_requirements() RETURNS trigger
            LANGUAGE plpgsql SET search_path = pg_catalog AS $body$
            BEGIN
                IF TG_OP = 'INSERT' THEN
                    IF NEW.accepted_requirements <> 0 OR
                        (NEW.assigned_requirements <> 0 AND NEW.state <> 'PendingMapping') THEN
                        RAISE EXCEPTION 'Invalid initial requirements';
                    END IF;
                ELSIF OLD.assigned_requirements <> NEW.assigned_requirements AND
                    (OLD.assigned_requirements <> 0 OR NEW.state <> 'MappingConfirmed') THEN
                    RAISE EXCEPTION 'Invalid requirement reassignment';
                END IF;
                RETURN NEW;
            END;
            $body$;
            CREATE TRIGGER guard_reference_requirements BEFORE INSERT OR UPDATE ON gccs.external_references
                FOR EACH ROW EXECUTE FUNCTION gccs.guard_reference_requirements();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE gccs.external_references IN ACCESS EXCLUSIVE MODE;
            DO $body$
            BEGIN
                IF EXISTS (SELECT FROM gccs.external_references WHERE assigned_requirements <> 0) THEN
                    RAISE EXCEPTION 'Cannot downgrade classified references';
                END IF;
            END;
            $body$;
            DROP TRIGGER guard_reference_requirements ON gccs.external_references;
            DROP FUNCTION gccs.guard_reference_requirements();
            ALTER TABLE gccs.external_references DROP CONSTRAINT ck_external_reference_requirements,
                DROP COLUMN accepted_requirements, DROP COLUMN assigned_requirements;
            """);
    }
}
