using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Gccs.Infrastructure.Persistence.Migrations;

// This history is SQL-only. No mapped entities or snapshot changes.
[DbContext(typeof(GccsDbContext))]
[Migration("20261226042900_InvalidateRevokedReferenceAssignments")]
public sealed class InvalidateRevokedReferenceAssignments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "external_reference_invalidations",
            schema: "gccs",
            columns: table => new
            {
                reference_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("external_reference_invalidations_pkey", x => x.reference_id);
                table.ForeignKey(name: "external_reference_invalidations_reference_id_fkey",
                    column: x => x.reference_id, principalSchema: "gccs", principalTable: "external_references",
                    principalColumn: "id", onDelete: ReferentialAction.Restrict);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE gccs.external_reference_policies, gccs.users, gccs.tenant_memberships, gccs.external_references,
                gccs.external_reference_invalidations IN ACCESS EXCLUSIVE MODE;
            DO $body$
            BEGIN
                IF EXISTS (SELECT FROM gccs.external_reference_policies)
                    OR EXISTS (SELECT FROM gccs.external_references)
                    OR EXISTS (SELECT FROM gccs.external_reference_invalidations) THEN
                    RAISE EXCEPTION 'Cannot downgrade populated external reference history';
                END IF;
            END;
            $body$;
            DROP TRIGGER IF EXISTS invalidate_reference_user ON gccs.users;
            DROP TRIGGER IF EXISTS invalidate_reference_membership ON gccs.tenant_memberships;
            DROP FUNCTION IF EXISTS gccs.external_reference_protections_ready();
            DROP FUNCTION IF EXISTS gccs.invalidate_external_reference_assignments();
            DROP TABLE gccs.external_reference_invalidations;
            """);
    }
}
