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
        migrationBuilder.Sql("""
            LOCK TABLE gccs.users, gccs.tenant_memberships, gccs.external_references IN SHARE ROW EXCLUSIVE MODE;
            CREATE TABLE gccs.external_reference_invalidations (
                reference_id uuid PRIMARY KEY REFERENCES gccs.external_references(id) ON DELETE RESTRICT
            );
            CREATE TRIGGER preserve_external_reference_invalidations
                BEFORE UPDATE OR DELETE OR TRUNCATE ON gccs.external_reference_invalidations
                FOR EACH STATEMENT EXECUTE FUNCTION gccs.protect_external_reference_history();

            -- Earlier assignments have no history proving uninterrupted authorization.
            INSERT INTO gccs.external_reference_invalidations (reference_id)
                SELECT id FROM gccs.external_references WHERE state <> 'Retired';

            -- Fixed object names, no caller-controlled SQL. Membership writers need no
            -- direct write access to the immutable history.
            CREATE FUNCTION gccs.invalidate_external_reference_assignments() RETURNS trigger
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $body$
            BEGIN
                IF TG_RELID = 'gccs.tenant_memberships'::regclass THEN
                    INSERT INTO gccs.external_reference_invalidations (reference_id)
                    SELECT r.id FROM gccs.external_references r
                    WHERE r.tenant_id = OLD.tenant_id AND r.state <> 'Retired'
                        AND (r.custodian_membership_id = OLD.id OR r.reviewer_membership_id = OLD.id)
                    ON CONFLICT DO NOTHING;
                ELSIF TG_RELID = 'gccs.users'::regclass THEN
                    INSERT INTO gccs.external_reference_invalidations (reference_id)
                    SELECT r.id FROM gccs.tenant_memberships m
                    JOIN gccs.external_references r ON r.tenant_id = m.tenant_id
                        AND (r.custodian_membership_id = m.id OR r.reviewer_membership_id = m.id)
                    WHERE m.user_id = OLD.id AND r.state <> 'Retired'
                    ON CONFLICT DO NOTHING;
                END IF;
                RETURN NULL;
            END;
            $body$;
            REVOKE ALL ON FUNCTION gccs.invalidate_external_reference_assignments() FROM PUBLIC;

            CREATE TRIGGER invalidate_reference_membership
                AFTER UPDATE OF status, role_name, user_id ON gccs.tenant_memberships
                FOR EACH ROW WHEN (OLD.status IS DISTINCT FROM NEW.status
                    OR OLD.role_name IS DISTINCT FROM NEW.role_name OR OLD.user_id IS DISTINCT FROM NEW.user_id)
                EXECUTE FUNCTION gccs.invalidate_external_reference_assignments();
            CREATE TRIGGER invalidate_reference_user
                AFTER UPDATE OF status ON gccs.users
                FOR EACH ROW WHEN (OLD.status IS DISTINCT FROM NEW.status)
                EXECUTE FUNCTION gccs.invalidate_external_reference_assignments();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE gccs.users, gccs.tenant_memberships, gccs.external_references,
                gccs.external_reference_invalidations IN ACCESS EXCLUSIVE MODE;
            DO $body$
            BEGIN
                IF EXISTS (SELECT FROM gccs.external_references)
                    OR EXISTS (SELECT FROM gccs.external_reference_invalidations) THEN
                    RAISE EXCEPTION 'Cannot downgrade populated external reference history';
                END IF;
            END;
            $body$;
            DROP TRIGGER invalidate_reference_user ON gccs.users;
            DROP TRIGGER invalidate_reference_membership ON gccs.tenant_memberships;
            DROP FUNCTION gccs.invalidate_external_reference_assignments();
            DROP TABLE gccs.external_reference_invalidations;
            """);
    }
}
