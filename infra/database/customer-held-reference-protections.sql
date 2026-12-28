-- Install after the customer-held EF migrations. This single statement either installs the
-- complete set or fails. Never replace a pre-existing function or reset history.
DO $install$
BEGIN
    LOCK TABLE gccs.external_reference_policies, gccs.users, gccs.tenant_memberships,
        gccs.external_references, gccs.external_reference_invalidations IN SHARE ROW EXCLUSIVE MODE;
    IF to_regprocedure('gccs.protect_external_reference_history()') IS NULL THEN
        CREATE FUNCTION gccs.protect_external_reference_history() RETURNS trigger
        LANGUAGE plpgsql AS $body$
        BEGIN
            RAISE EXCEPTION 'External reference history is immutable';
        END;
        $body$;
        CREATE TRIGGER protect_external_reference_policies
            BEFORE UPDATE OR DELETE OR TRUNCATE ON gccs.external_reference_policies
            FOR EACH STATEMENT EXECUTE FUNCTION gccs.protect_external_reference_history();
        CREATE TRIGGER preserve_external_references
            BEFORE DELETE OR TRUNCATE ON gccs.external_references
            FOR EACH STATEMENT EXECUTE FUNCTION gccs.protect_external_reference_history();
        CREATE TRIGGER preserve_external_reference_identity
            BEFORE UPDATE OF id, tenant_id, contract_id, contract_clause_id, obligation_id, code,
                custodian_membership_id, reviewer_membership_id, created_at, created_by, request_id
            ON gccs.external_references
            FOR EACH ROW EXECUTE FUNCTION gccs.protect_external_reference_history();
        CREATE TRIGGER preserve_retired_external_reference
            BEFORE UPDATE ON gccs.external_references
            FOR EACH ROW WHEN (OLD.state = 'Retired' OR NEW.revision <> OLD.revision + 1)
            EXECUTE FUNCTION gccs.protect_external_reference_history();
    END IF;

    -- Rolling back only the second (empty) migration retains the first four triggers.
    IF to_regprocedure('gccs.invalidate_external_reference_assignments()') IS NULL THEN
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
    END IF;

    -- Install on both new and previously protected databases. Never overwrite a partial guard.
    IF NOT EXISTS (
        SELECT FROM pg_catalog.pg_constraint
        WHERE conrelid = 'gccs.external_references'::regclass
            AND conname = 'ck_external_reference_requirements' AND contype = 'c' AND convalidated
    ) THEN
        RAISE EXCEPTION 'Apply the reference requirements migration before installing protections';
    END IF;
    IF to_regprocedure('gccs.guard_reference_requirements()') IS NULL THEN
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
    END IF;
    IF NOT EXISTS (
        SELECT FROM pg_catalog.pg_trigger
        WHERE tgrelid = 'gccs.external_references'::regclass
            AND tgname = 'guard_reference_requirements'
            AND tgfoid = to_regprocedure('gccs.guard_reference_requirements()')
            AND tgenabled IN ('O', 'A') AND NOT tgisinternal
            AND tgtype = 23 -- BEFORE INSERT OR UPDATE FOR EACH ROW
            AND tgqual IS NULL AND tgattr = ''::int2vector
    ) THEN
        RAISE EXCEPTION 'Incomplete reference requirement protections';
    END IF;

    IF to_regprocedure('gccs.external_reference_protections_ready()') IS NULL THEN
        CREATE FUNCTION gccs.external_reference_protections_ready() RETURNS boolean
        LANGUAGE sql STABLE SET search_path = pg_catalog AS $check$
            SELECT count(*) = 7
            FROM pg_catalog.pg_trigger t
            JOIN (VALUES
                ('external_reference_policies', 'protect_external_reference_policies', 'protect_external_reference_history'),
                ('external_references', 'preserve_external_references', 'protect_external_reference_history'),
                ('external_references', 'preserve_external_reference_identity', 'protect_external_reference_history'),
                ('external_references', 'preserve_retired_external_reference', 'protect_external_reference_history'),
                ('external_reference_invalidations', 'preserve_external_reference_invalidations', 'protect_external_reference_history'),
                ('tenant_memberships', 'invalidate_reference_membership', 'invalidate_external_reference_assignments'),
                ('users', 'invalidate_reference_user', 'invalidate_external_reference_assignments')
            ) expected(relation_name, trigger_name, function_name)
                ON t.tgrelid = to_regclass('gccs.' || expected.relation_name)
                AND t.tgname = expected.trigger_name
                AND t.tgfoid = to_regprocedure('gccs.' || expected.function_name || '()')
            WHERE t.tgenabled IN ('O', 'A') AND NOT t.tgisinternal
                AND current_setting('session_replication_role') = 'origin'
        $check$;
    END IF;
    IF gccs.external_reference_protections_ready() IS NOT TRUE THEN
        RAISE EXCEPTION 'Incomplete customer-held reference protections';
    END IF;
END;
$install$;
