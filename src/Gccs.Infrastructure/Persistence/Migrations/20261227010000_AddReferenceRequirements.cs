using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Gccs.Infrastructure.Persistence.Migrations;

[DbContext(typeof(GccsDbContext))]
[Migration("20261227010000_AddReferenceRequirements")]
public sealed class AddReferenceRequirements : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "assigned_requirements", schema: "gccs", table: "external_references",
            type: "integer", nullable: false, defaultValue: 0);
        migrationBuilder.AddColumn<int>(
            name: "accepted_requirements", schema: "gccs", table: "external_references",
            type: "integer", nullable: false, defaultValue: 0);
        migrationBuilder.AddCheckConstraint(
            name: "ck_external_reference_requirements", schema: "gccs", table: "external_references",
            sql: "assigned_requirements BETWEEN 0 AND 31 AND accepted_requirements BETWEEN 0 AND 31 AND (accepted_requirements & assigned_requirements) = accepted_requirements AND (accepted_requirements = 0 OR (state = 'Reviewed' AND outcome IS NOT DISTINCT FROM 'Reviewed' AND due_at IS NOT NULL)) AND (assigned_requirements = 0 OR state <> 'Reviewed' OR accepted_requirements <> 0)");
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
            DROP TRIGGER IF EXISTS guard_reference_requirements ON gccs.external_references;
            DROP FUNCTION IF EXISTS gccs.guard_reference_requirements();
            ALTER TABLE gccs.external_references DROP CONSTRAINT ck_external_reference_requirements,
                DROP COLUMN accepted_requirements, DROP COLUMN assigned_requirements;
            """);
    }
}
