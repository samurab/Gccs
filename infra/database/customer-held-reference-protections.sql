-- Install after the customer-held EF migrations. This single statement either installs the
-- complete set or fails. Only reviewed policy writers are eligible for upgrade. Preserve all journals.
DO $install$
DECLARE
    writer_hash text;
    initial_writer constant text := '2310b8f32b7b28e938f7230fd54688c032aebae8f88fdf28cb6a3ae063f97d82';
    withdrawal_writer constant text := '4cb72bac7a5a1589b5f2ec28236f4a30aa069f83804fe71764de870a2316471c';
    current_writer constant text := '9f3e62fbc0a2b8d2eba4f4c80050a21832d4000a96bc923ba9eecf09566061ad';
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
    -- No runtime INSERT on any journal. Grant EXECUTE separately to the reviewed
    -- application role only. The service supplies authenticated identities, never HTTP fields.
    SELECT encode(sha256(convert_to(replace(prosrc,chr(13),''),'UTF8')),'hex') INTO writer_hash
    FROM pg_proc WHERE oid=to_regprocedure('gccs.apply_evidence_policy_action(uuid,uuid,bigint,text,uuid)');
    IF writer_hash IS NULL THEN
        CREATE TRIGGER preserve_evidence_policy_actions
            BEFORE UPDATE OR DELETE OR TRUNCATE ON gccs.evidence_policy_actions
            FOR EACH STATEMENT EXECUTE FUNCTION gccs.protect_external_reference_history();
    ELSIF writer_hash NOT IN (initial_writer, withdrawal_writer, current_writer)
        OR EXISTS (SELECT FROM pg_proc WHERE oid=to_regprocedure('gccs.apply_evidence_policy_action(uuid,uuid,bigint,text,uuid)')
            AND (NOT prosecdef OR (writer_hash <> current_writer AND proowner <> current_user::regrole))) THEN
        RAISE EXCEPTION 'Review existing evidence policy writer before upgrade';
    END IF;
    IF writer_hash IS NULL OR writer_hash = initial_writer THEN
        CREATE TRIGGER preserve_evidence_policy_withdrawals
            BEFORE UPDATE OR DELETE OR TRUNCATE ON gccs.evidence_policy_withdrawals
            FOR EACH STATEMENT EXECUTE FUNCTION gccs.protect_external_reference_history();
    END IF;
    -- CREATE OR REPLACE preserves reviewed role grants. Reject public execution before upgrading.
    IF writer_hash IS NULL OR writer_hash <> current_writer THEN
        IF EXISTS (SELECT FROM pg_proc p, LATERAL aclexplode(COALESCE(p.proacl,acldefault('f',p.proowner))) acl
            WHERE p.oid=to_regprocedure('gccs.apply_evidence_policy_action(uuid,uuid,bigint,text,uuid)')
              AND acl.grantee=0 AND acl.privilege_type='EXECUTE') THEN
            RAISE EXCEPTION 'Evidence policy writer cannot be public';
        END IF;
        CREATE OR REPLACE FUNCTION gccs.apply_evidence_policy_action(
            scope_id uuid, actor uuid, source_seq bigint, operation text, requested uuid)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $writer$
        DECLARE
            source jsonb;
            prior gccs.evidence_policy_actions%ROWTYPE;
            member_id uuid;
            proposed timestamptz;
            event_id uuid := gen_random_uuid();
            stamp timestamptz := clock_timestamp();
            next_revision integer;
        BEGIN
            IF scope_id IS NULL OR actor IS NULL OR operation IS NULL OR
               operation NOT IN ('Requested','Approved','Suspended','Withdrawn') OR
               (operation IN ('Approved','Withdrawn')) <> (requested IS NOT NULL) THEN RETURN false; END IF;
            -- Require the same serialization if called outside the application transaction.
            LOCK TABLE gccs.external_reference_policies IN SHARE ROW EXCLUSIVE MODE NOWAIT;
            IF NOT gccs.external_reference_protections_ready() OR NOT EXISTS (
                SELECT FROM pg_trigger WHERE tgrelid='gccs.evidence_policy_actions'::regclass
                AND tgname='preserve_evidence_policy_actions' AND tgenabled IN ('O','A') AND tgtype=58 AND tgqual IS NULL AND tgattr=''::int2vector
                AND tgfoid='gccs.protect_external_reference_history()'::regprocedure
            ) THEN RETURN false; END IF;

            SELECT m.id INTO member_id FROM gccs.tenant_memberships m
            JOIN gccs.users u ON u.id=m.user_id JOIN gccs.tenants t ON t.id=m.tenant_id
            WHERE m.tenant_id=scope_id AND m.user_id=actor AND m.role_name IN ('Admin','Owner')
              AND m.status='Active' AND u.status='Active' AND t.status IN ('Active','Trialing')
              AND t.data_posture='NoCui' FOR SHARE OF m,u,t;
            IF NOT FOUND THEN RETURN false; END IF;
            SELECT payload::jsonb INTO source FROM gccs.external_reference_policies
            WHERE tenant_id=scope_id AND sequence=source_seq
              AND sequence=(SELECT max(sequence) FROM gccs.external_reference_policies WHERE tenant_id=scope_id)
              AND sequence>(SELECT sequence FROM gccs.external_reference_policies WHERE tenant_id IS NULL
                  ORDER BY sequence DESC LIMIT 1)
              AND (SELECT payload FROM gccs.external_reference_policies WHERE tenant_id IS NULL
                  ORDER BY sequence DESC LIMIT 1)='Enabled';
            IF NOT FOUND OR (source->>'tenantId')::uuid IS DISTINCT FROM scope_id
               OR source->'enabled' IS DISTINCT FROM 'true'::jsonb
               OR source->'manualTransferApproved' IS DISTINCT FROM 'true'::jsonb
               OR COALESCE(source->>'mode','') NOT IN ('ManualLookup','ApprovedPortal') THEN RETURN false; END IF;
            SELECT count(*)+1 INTO next_revision FROM gccs.external_reference_policies WHERE tenant_id=scope_id;
            IF (source->>'revision')::int IS DISTINCT FROM next_revision-1 THEN RETURN false; END IF;

            -- A portal change and a renewal cannot both target this revision, even
            -- when the caller has portal configuration switched off.
            stamp := clock_timestamp();
            IF operation IN ('Requested','Approved') AND (source->>'expiresAt')::timestamptz > stamp
                AND EXISTS (SELECT FROM gccs.portal_decisions d
                    WHERE d.tenant_id=scope_id AND d.policy_sequence=source_seq AND d.action='PortalRequested'
                      AND d.occurred_at + interval '24 hours' > stamp
                      AND NOT EXISTS (SELECT FROM gccs.portal_decisions r WHERE r.request_id=d.id))
            THEN RETURN false; END IF;
            IF operation IN ('Requested','Approved') AND
               ((source->>'expiresAt')::timestamptz <= stamp + interval '168 hours') IS NOT TRUE
            THEN RETURN false; END IF;
            IF NOT EXISTS (SELECT FROM pg_trigger WHERE tgrelid='gccs.evidence_policy_withdrawals'::regclass
                AND tgname='preserve_evidence_policy_withdrawals' AND tgenabled IN ('O','A')
                AND tgtype=58 AND tgqual IS NULL AND tgattr=''::int2vector
                AND tgfoid='gccs.protect_external_reference_history()'::regprocedure)
            THEN RETURN false; END IF;
            SELECT * INTO prior FROM gccs.evidence_policy_actions
            WHERE tenant_id=scope_id AND policy_sequence=source_seq AND action='Requested'
              AND NOT EXISTS (SELECT FROM gccs.evidence_policy_withdrawals w WHERE w.request_id=evidence_policy_actions.id)
            ORDER BY occurred_at DESC LIMIT 1;
            IF operation='Withdrawn' THEN
                IF prior.id IS DISTINCT FROM requested OR prior.actor_id<>actor OR prior.membership_id<>member_id OR
                   prior.occurred_at + interval '24 hours' <= stamp THEN RETURN false; END IF;
                INSERT INTO gccs.evidence_policy_withdrawals(request_id,occurred_at) VALUES(requested,stamp);
                RETURN true;
            ELSIF operation='Requested' THEN
                IF prior.occurred_at + interval '24 hours' > stamp THEN RETURN false; END IF;
                proposed := greatest(stamp,(source->>'expiresAt')::timestamptz) + interval '720 hours';
            ELSIF operation='Approved' THEN
                IF prior.id IS DISTINCT FROM requested OR prior.actor_id=actor OR
                   prior.occurred_at + interval '24 hours' <= stamp THEN RETURN false; END IF;
                PERFORM 1 FROM gccs.tenant_memberships m JOIN gccs.users u ON u.id=m.user_id
                WHERE m.id=prior.membership_id AND m.tenant_id=scope_id AND m.user_id=prior.actor_id
                  AND m.role_name IN ('Admin','Owner') AND m.status='Active' AND u.status='Active'
                FOR SHARE OF m,u;
                IF NOT FOUND THEN RETURN false; END IF;
                proposed := prior.expires_at;
                -- Preserve every approved field except revision, expiry and fresh approval ID.
                INSERT INTO gccs.external_reference_policies(tenant_id,payload) VALUES(scope_id,
                    (source || jsonb_build_object('revision',next_revision,'approvalId',event_id::text,
                     'expiresAt',to_char(proposed AT TIME ZONE 'UTC','YYYY-MM-DD"T"HH24:MI:SS.US"Z"')))::text);
            ELSE
                INSERT INTO gccs.external_reference_policies(tenant_id,payload) VALUES(scope_id,'Disabled');
            END IF;
            INSERT INTO gccs.evidence_policy_actions
                (id,tenant_id,membership_id,actor_id,policy_sequence,action,occurred_at,expires_at,request_id)
            VALUES(event_id,scope_id,member_id,actor,source_seq,operation,stamp,proposed,requested);
            RETURN true;
        END;
        $writer$;
        REVOKE ALL ON FUNCTION gccs.apply_evidence_policy_action(uuid,uuid,bigint,text,uuid) FROM PUBLIC;
    END IF;
    IF EXISTS (
        SELECT FROM pg_catalog.pg_proc AS p
        CROSS JOIN LATERAL pg_catalog.aclexplode(COALESCE(p.proacl,pg_catalog.acldefault('f',p.proowner))) AS acl
        WHERE p.oid='gccs.apply_evidence_policy_action(uuid,uuid,bigint,text,uuid)'::regprocedure
            AND acl.grantee=0 AND acl.privilege_type='EXECUTE'
    ) THEN
        RAISE EXCEPTION 'Evidence policy writer cannot be public';
    END IF;
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_trigger WHERE tgrelid='gccs.evidence_policy_actions'::regclass
        AND tgname='preserve_evidence_policy_actions' AND tgenabled IN ('O','A') AND tgtype=58 AND tgqual IS NULL AND tgattr=''::int2vector
        AND tgfoid='gccs.protect_external_reference_history()'::regprocedure) THEN
        RAISE EXCEPTION 'Incomplete evidence policy action protections';
    END IF;
    IF NOT EXISTS (SELECT FROM pg_trigger WHERE tgrelid='gccs.evidence_policy_withdrawals'::regclass
        AND tgname='preserve_evidence_policy_withdrawals' AND tgenabled IN ('O','A')
        AND tgtype=58 AND tgqual IS NULL AND tgattr=''::int2vector
        AND tgfoid='gccs.protect_external_reference_history()'::regprocedure) THEN
        RAISE EXCEPTION 'Incomplete evidence policy withdrawal protections';
    END IF;
    -- Separate capability, never grant the runtime direct journal INSERT.
    IF to_regprocedure('gccs.apply_portal_decision(uuid,uuid,bigint,text,uuid,text)') IS NULL THEN
        CREATE TRIGGER preserve_portal_decisions
            BEFORE UPDATE OR DELETE OR TRUNCATE ON gccs.portal_decisions
            FOR EACH STATEMENT EXECUTE FUNCTION gccs.protect_external_reference_history();

        CREATE FUNCTION gccs.apply_portal_decision(scope_id uuid, actor uuid, source_seq bigint,
            operation text, requested uuid, destination text)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $portal$
        DECLARE
            source jsonb;
            prior gccs.portal_decisions%ROWTYPE;
            member_id uuid;
            stamp timestamptz;
            event_id uuid := gen_random_uuid();
            next_revision integer;
            host text;
        BEGIN
            IF operation IS NULL OR operation NOT IN ('PortalRequested','PortalApproved','PortalRejected','PortalWithdrawn')
                OR (operation='PortalRequested') <> (requested IS NULL)
                OR (operation='PortalRequested') <> (destination IS NOT NULL) THEN RETURN false; END IF;
            LOCK TABLE gccs.external_reference_policies IN SHARE ROW EXCLUSIVE MODE NOWAIT;
            IF NOT gccs.external_reference_protections_ready() OR NOT EXISTS (
                SELECT FROM pg_trigger WHERE tgrelid='gccs.portal_decisions'::regclass
                AND tgname='preserve_portal_decisions' AND tgenabled IN ('O','A') AND tgtype=58
                AND tgqual IS NULL AND tgattr=''::int2vector
                AND tgfoid='gccs.protect_external_reference_history()'::regprocedure
            ) THEN RETURN false; END IF;
            SELECT m.id INTO member_id FROM gccs.tenant_memberships m
            JOIN gccs.users u ON u.id=m.user_id JOIN gccs.tenants t ON t.id=m.tenant_id
            WHERE m.tenant_id=scope_id AND m.user_id=actor AND m.role_name IN ('Admin','Owner')
              AND m.status='Active' AND u.status='Active' AND t.status IN ('Active','Trialing')
              AND t.data_posture='NoCui' FOR SHARE OF m,u,t;
            IF NOT FOUND THEN RETURN false; END IF;
            SELECT payload::jsonb INTO source FROM gccs.external_reference_policies
            WHERE tenant_id=scope_id AND sequence=source_seq
              AND sequence=(SELECT max(sequence) FROM gccs.external_reference_policies WHERE tenant_id=scope_id)
              AND sequence>(SELECT sequence FROM gccs.external_reference_policies WHERE tenant_id IS NULL
                  ORDER BY sequence DESC LIMIT 1)
              AND (SELECT payload FROM gccs.external_reference_policies WHERE tenant_id IS NULL
                  ORDER BY sequence DESC LIMIT 1)='Enabled';
            IF NOT FOUND OR (source->>'tenantId')::uuid IS DISTINCT FROM scope_id
               OR source->'manualTransferApproved' IS DISTINCT FROM 'true'::jsonb
               OR (source->>'mode'='ApprovedPortal' AND source->'enabled'='true'::jsonb
                    AND source->>'origin'='https://'||(source->>'approvedHost')
                    AND source->>'page'=source->>'approvedPage'
                   OR source->>'mode'='PortalSetup' AND source->'enabled'='false'::jsonb
                    AND NOT (source ?| ARRAY['page','origin','approvedPage'])) IS NOT TRUE
            THEN RETURN false; END IF;
            host := source->>'approvedHost';
            SELECT count(*)+1 INTO next_revision FROM gccs.external_reference_policies WHERE tenant_id=scope_id;
            IF (source->>'revision')::int IS DISTINCT FROM next_revision-1 OR host IS NULL OR host LIKE 'xn--%'
                OR length(split_part(host,'.',1))>63 OR host COLLATE "C" !~ '^[a-z0-9]([a-z0-9-]*[a-z0-9])?[.]sharepoint[.]us$'
            THEN RETURN false; END IF;
            SELECT * INTO prior FROM gccs.portal_decisions d WHERE d.tenant_id=scope_id
                AND d.policy_sequence=source_seq AND d.action='PortalRequested'
                AND NOT EXISTS (SELECT FROM gccs.portal_decisions r WHERE r.request_id=d.id)
                ORDER BY d.occurred_at DESC LIMIT 1;
            IF requested IS NOT NULL THEN
                IF prior.id IS DISTINCT FROM requested THEN RETURN false; END IF;
                IF operation='PortalWithdrawn' THEN
                    IF prior.actor_id<>actor OR prior.membership_id<>member_id THEN RETURN false; END IF;
                ELSIF prior.actor_id=actor OR prior.membership_id=member_id THEN RETURN false;
                ELSIF operation='PortalApproved' THEN
                    PERFORM 1 FROM gccs.tenant_memberships m JOIN gccs.users u ON u.id=m.user_id
                    WHERE m.id=prior.membership_id AND m.tenant_id=scope_id AND m.user_id=prior.actor_id
                      AND m.role_name IN ('Admin','Owner') AND m.status='Active' AND u.status='Active'
                    FOR SHARE OF m,u;
                    IF NOT FOUND THEN RETURN false; END IF;
                END IF;
            END IF;
            stamp := clock_timestamp();
            IF ((source->>'expiresAt')::timestamptz > stamp) IS NOT TRUE OR EXISTS (
                SELECT FROM gccs.evidence_policy_actions a WHERE a.tenant_id=scope_id AND a.policy_sequence=source_seq
                AND a.action='Requested' AND a.occurred_at + interval '24 hours' > stamp
                AND NOT EXISTS (SELECT FROM gccs.evidence_policy_withdrawals w WHERE w.request_id=a.id)
            ) THEN RETURN false; END IF;
            IF operation='PortalRequested' THEN
                IF prior.occurred_at + interval '24 hours' > stamp OR lower(destination)=lower(source->>'page')
                    OR length(split_part(destination,'/',3))>64 OR length(split_part(destination,'/',5))>69
                    OR destination COLLATE "C" !~ '^/sites/[A-Za-z0-9][A-Za-z0-9_-]*/SitePages/[A-Za-z0-9][A-Za-z0-9_-]*[.]aspx$'
                THEN RETURN false; END IF;
            ELSIF prior.occurred_at + interval '24 hours' <= stamp THEN RETURN false;
            ELSIF operation='PortalApproved' THEN
                INSERT INTO gccs.external_reference_policies(tenant_id,payload) VALUES(scope_id,
                    (source || jsonb_build_object('revision',next_revision,'approvalId',event_id::text,
                        'enabled',true,'mode','ApprovedPortal','origin','https://'||host,
                        'approvedPage',prior.page,'page',prior.page))::text);
            END IF;
            INSERT INTO gccs.portal_decisions(id,tenant_id,policy_sequence,actor_id,membership_id,action,occurred_at,page,request_id)
            VALUES(event_id,scope_id,source_seq,actor,member_id,operation,stamp,destination,requested);
            RETURN true;
        END;
        $portal$;
        REVOKE ALL ON FUNCTION gccs.apply_portal_decision(uuid,uuid,bigint,text,uuid,text) FROM PUBLIC;
    END IF;
    IF NOT EXISTS (SELECT FROM pg_trigger WHERE tgrelid='gccs.portal_decisions'::regclass
        AND tgname='preserve_portal_decisions' AND tgenabled IN ('O','A') AND tgtype=58 AND tgqual IS NULL
        AND tgattr=''::int2vector AND tgfoid='gccs.protect_external_reference_history()'::regprocedure)
        OR EXISTS (SELECT FROM pg_proc p, LATERAL aclexplode(COALESCE(p.proacl,acldefault('f',p.proowner))) acl
            WHERE p.oid='gccs.apply_portal_decision(uuid,uuid,bigint,text,uuid,text)'::regprocedure
                AND acl.grantee=0 AND acl.privilege_type='EXECUTE')
    THEN RAISE EXCEPTION 'Incomplete portal decision protections'; END IF;
END;
$install$;
