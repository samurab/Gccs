-- The bundle builder supplies the ordered IDs from the exact EF script being shipped.
SET LOCAL search_path = pg_catalog;
SET LOCAL lock_timeout = '5s';
DO $verify$
DECLARE
    expected text[] := ARRAY[/*MIGRATION_IDS*/];
    final_check constant boolean := /*FINAL_CHECK*/;
    historical constant text := '20261018171852_AddDurableObjectWriteIntents';
    applied text[] := ARRAY[]::text[];
    present boolean;
    mismatch text;
BEGIN
    -- A matching definition on an unlogged relation cannot preserve the journal after a crash.
    IF EXISTS (
        SELECT FROM pg_class
        WHERE relnamespace = to_regnamespace('gccs')
          AND relname IN ('__EFMigrationsHistory','object_write_intents','object_cleanup',
                          'report_exports','contract_documents','evidence_file_versions')
          AND (relkind <> 'r' OR relpersistence <> 'p')
    ) THEN
        RAISE EXCEPTION 'Migration drift: nonpersistent or unexpected relation type';
    END IF;
    IF to_regclass('gccs."__EFMigrationsHistory"') IS NOT NULL THEN
        SELECT coalesce(array_agg("MigrationId"::text ORDER BY "MigrationId" COLLATE "C"), ARRAY[]::text[])
          INTO applied FROM gccs."__EFMigrationsHistory";
    END IF;
    IF cardinality(applied) = 0 AND EXISTS (
        SELECT FROM pg_class WHERE relnamespace = to_regnamespace('gccs')
        AND relkind IN ('r','p') AND relname <> '__EFMigrationsHistory'
    ) THEN
        RAISE EXCEPTION 'Migration drift: populated schema without migration history';
    END IF;

    present := historical = ANY(applied);
    -- Only the known 0.2.0 lineage can omit the restored migration between applied IDs.
    IF final_check THEN
        IF applied <> expected THEN RAISE EXCEPTION 'Migration drift: incomplete final history'; END IF;
    ELSE
        IF NOT present AND cardinality(applied) <= array_position(expected, '20261230192000_AddPortalDecisions') - 1 THEN
            expected := array_remove(expected, historical);
        END IF;
        IF applied <> expected[1:cardinality(applied)] THEN
            RAISE EXCEPTION 'Migration drift: unknown, duplicate or non-contiguous history';
        END IF;
    END IF;

    IF NOT present THEN
        IF to_regclass('gccs.object_write_intents') IS NOT NULL
           OR to_regtype('gccs.object_write_intents') IS NOT NULL OR EXISTS (
            SELECT FROM pg_attribute a JOIN pg_class t ON t.oid = a.attrelid
            WHERE t.relnamespace = to_regnamespace('gccs') AND NOT a.attisdropped
              AND t.relname IN ('object_cleanup','report_exports','contract_documents','evidence_file_versions')
              AND (a.attname IN ('object_write_intent_id','object_write_intent_tenant_id')
                   OR (t.relname = 'object_cleanup' AND a.attname = 'expected_e_tag'))
        ) THEN
            RAISE EXCEPTION 'Migration drift: object-write schema without history';
        END IF;
    END IF;

    -- Compare definitions, not just names. Ignore unrelated additive objects.
    WITH required(kind, relation, object_name, definition) AS (VALUES
        ('column', 'contract_documents', 'object_write_intent_id', 'uuid'),
        ('column', 'contract_documents', 'object_write_intent_tenant_id', 'uuid'),
        ('column', 'evidence_file_versions', 'object_write_intent_id', 'uuid'),
        ('column', 'evidence_file_versions', 'object_write_intent_tenant_id', 'uuid'),
        ('column', 'object_cleanup', 'expected_e_tag', 'character varying(200)'),
        ('column', 'object_cleanup', 'object_write_intent_id', 'uuid'),
        ('column', 'object_write_intents', 'actor_user_id', 'uuid NOT NULL'),
        ('column', 'object_write_intents', 'container', 'character varying(32) NOT NULL'),
        ('column', 'object_write_intents', 'created_at', 'timestamp with time zone NOT NULL'),
        ('column', 'object_write_intents', 'e_tag', 'character varying(200)'),
        ('column', 'object_write_intents', 'generation', 'bigint NOT NULL'),
        ('column', 'object_write_intents', 'id', 'uuid NOT NULL'),
        ('column', 'object_write_intents', 'lease_until', 'timestamp with time zone NOT NULL'),
        ('column', 'object_write_intents', 'object_name', 'character varying(1024) NOT NULL'),
        ('column', 'object_write_intents', 'owner_id', 'uuid NOT NULL'),
        ('column', 'object_write_intents', 'resource_id', 'uuid NOT NULL'),
        ('column', 'object_write_intents', 'resource_lease_id', 'uuid'),
        ('column', 'object_write_intents', 'resource_type', 'character varying(32) NOT NULL'),
        ('column', 'object_write_intents', 'result_code', 'character varying(128)'),
        ('column', 'object_write_intents', 'state', 'character varying(32) NOT NULL'),
        ('column', 'object_write_intents', 'tenant_id', 'uuid NOT NULL'),
        ('column', 'object_write_intents', 'updated_at', 'timestamp with time zone NOT NULL'),
        ('column', 'report_exports', 'object_write_intent_id', 'uuid'),
        ('constraint', 'contract_documents', 'FK_contract_documents_contracts_object_write_intent_tenant_id_~', 'FOREIGN KEY (object_write_intent_tenant_id, contract_id) REFERENCES gccs.contracts(tenant_id, id) ON DELETE RESTRICT'),
        ('constraint', 'contract_documents', 'FK_contract_documents_object_write_intents_object_write_intent~', 'FOREIGN KEY (object_write_intent_tenant_id, object_write_intent_id) REFERENCES gccs.object_write_intents(tenant_id, id) ON DELETE RESTRICT'),
        ('constraint', 'contract_documents', 'ck_contract_documents_intent_pair', 'CHECK (((object_write_intent_id IS NULL) = (object_write_intent_tenant_id IS NULL)))'),
        ('constraint', 'evidence_file_versions', 'FK_evidence_file_versions_evidence_items_object_write_intent_t~', 'FOREIGN KEY (object_write_intent_tenant_id, evidence_item_id) REFERENCES gccs.evidence_items(tenant_id, id) ON DELETE RESTRICT'),
        ('constraint', 'evidence_file_versions', 'FK_evidence_file_versions_object_write_intents_object_write_in~', 'FOREIGN KEY (object_write_intent_tenant_id, object_write_intent_id) REFERENCES gccs.object_write_intents(tenant_id, id) ON DELETE RESTRICT'),
        ('constraint', 'evidence_file_versions', 'ck_evidence_file_versions_intent_pair', 'CHECK (((object_write_intent_id IS NULL) = (object_write_intent_tenant_id IS NULL)))'),
        ('constraint', 'object_cleanup', 'FK_object_cleanup_object_write_intents_tenant_id_object_write_~', 'FOREIGN KEY (tenant_id, object_write_intent_id) REFERENCES gccs.object_write_intents(tenant_id, id) ON DELETE RESTRICT'),
        ('constraint', 'object_write_intents', 'AK_object_write_intents_tenant_id_id', 'UNIQUE (tenant_id, id)'),
        ('constraint', 'object_write_intents', 'FK_object_write_intents_tenants_tenant_id', 'FOREIGN KEY (tenant_id) REFERENCES gccs.tenants(id) ON DELETE RESTRICT'),
        ('constraint', 'object_write_intents', 'PK_object_write_intents', 'PRIMARY KEY (id)'),
        ('constraint', 'report_exports', 'FK_report_exports_object_write_intents_tenant_id_object_write_~', 'FOREIGN KEY (tenant_id, object_write_intent_id) REFERENCES gccs.object_write_intents(tenant_id, id) ON DELETE RESTRICT'),
        ('index', 'contract_documents', 'IX_contract_documents_object_write_intent_tenant_id_contract_id', 'CREATE INDEX "IX_contract_documents_object_write_intent_tenant_id_contract_id" ON gccs.contract_documents USING btree (object_write_intent_tenant_id, contract_id)'),
        ('index', 'contract_documents', 'IX_contract_documents_object_write_intent_tenant_id_object_wri~', 'CREATE INDEX "IX_contract_documents_object_write_intent_tenant_id_object_wri~" ON gccs.contract_documents USING btree (object_write_intent_tenant_id, object_write_intent_id)'),
        ('index', 'evidence_file_versions', 'IX_evidence_file_versions_object_write_intent_tenant_id_eviden~', 'CREATE INDEX "IX_evidence_file_versions_object_write_intent_tenant_id_eviden~" ON gccs.evidence_file_versions USING btree (object_write_intent_tenant_id, evidence_item_id)'),
        ('index', 'evidence_file_versions', 'IX_evidence_file_versions_object_write_intent_tenant_id_object~', 'CREATE INDEX "IX_evidence_file_versions_object_write_intent_tenant_id_object~" ON gccs.evidence_file_versions USING btree (object_write_intent_tenant_id, object_write_intent_id)'),
        ('index', 'object_cleanup', 'IX_object_cleanup_object_write_intent_id', 'CREATE UNIQUE INDEX "IX_object_cleanup_object_write_intent_id" ON gccs.object_cleanup USING btree (object_write_intent_id) WHERE ((object_write_intent_id IS NOT NULL) AND (completed_at IS NULL))'),
        ('index', 'object_cleanup', 'IX_object_cleanup_tenant_id_object_write_intent_id', 'CREATE INDEX "IX_object_cleanup_tenant_id_object_write_intent_id" ON gccs.object_cleanup USING btree (tenant_id, object_write_intent_id)'),
        ('index', 'object_write_intents', 'AK_object_write_intents_tenant_id_id', 'CREATE UNIQUE INDEX "AK_object_write_intents_tenant_id_id" ON gccs.object_write_intents USING btree (tenant_id, id)'),
        ('index', 'object_write_intents', 'IX_object_write_intents_state_lease_until', 'CREATE INDEX "IX_object_write_intents_state_lease_until" ON gccs.object_write_intents USING btree (state, lease_until)'),
        ('index', 'object_write_intents', 'IX_object_write_intents_tenant_id_container_object_name', 'CREATE UNIQUE INDEX "IX_object_write_intents_tenant_id_container_object_name" ON gccs.object_write_intents USING btree (tenant_id, container, object_name)'),
        ('index', 'object_write_intents', 'PK_object_write_intents', 'CREATE UNIQUE INDEX "PK_object_write_intents" ON gccs.object_write_intents USING btree (id)'),
        ('index', 'report_exports', 'IX_report_exports_tenant_id_object_write_intent_id', 'CREATE INDEX "IX_report_exports_tenant_id_object_write_intent_id" ON gccs.report_exports USING btree (tenant_id, object_write_intent_id)')
    ), collisions AS (
        -- Index names share a schema namespace. Constraint names are per table.
        SELECT r.object_name FROM required r
        JOIN pg_class t ON t.relnamespace = to_regnamespace('gccs') AND t.relname = r.object_name
        WHERE r.kind = 'index'
        UNION ALL
        SELECT r.object_name FROM required r
        JOIN pg_class t ON t.relnamespace = to_regnamespace('gccs') AND t.relname = r.relation
        JOIN pg_constraint c ON c.conrelid = t.oid AND c.conname = r.object_name
        WHERE r.kind = 'constraint'
    ), actual AS (
        SELECT 'column' AS kind, t.relname AS relation, a.attname AS object_name,
               format_type(a.atttypid,a.atttypmod) || CASE WHEN a.attnotnull THEN ' NOT NULL' ELSE '' END AS definition
        FROM pg_attribute a JOIN pg_class t ON t.oid = a.attrelid
        WHERE t.relnamespace = to_regnamespace('gccs') AND t.relkind = 'r'
          AND a.attnum > 0 AND NOT a.attisdropped AND NOT a.atthasdef AND a.attidentity = ''
        UNION ALL
        SELECT 'constraint', t.relname, c.conname, pg_get_constraintdef(c.oid)
        FROM pg_constraint c JOIN pg_class t ON t.oid = c.conrelid
        WHERE t.relnamespace = to_regnamespace('gccs') AND c.contype IN ('p','u','c','f')
          AND c.convalidated AND NOT EXISTS (
              SELECT FROM pg_trigger g WHERE g.tgconstraint = c.oid AND g.tgenabled NOT IN ('O','A'))
        UNION ALL
        SELECT 'index', t.relname, i.relname, pg_get_indexdef(i.oid)
        FROM pg_index x JOIN pg_class t ON t.oid = x.indrelid JOIN pg_class i ON i.oid = x.indexrelid
        WHERE t.relnamespace = to_regnamespace('gccs') AND x.indisvalid AND x.indisready
    ), missing AS (
        SELECT * FROM required EXCEPT SELECT * FROM actual
    )
    SELECT object_name INTO mismatch FROM (
        SELECT object_name FROM collisions WHERE NOT present
        UNION ALL
        SELECT object_name FROM missing WHERE present
    ) differences LIMIT 1;
    IF FOUND AND NOT present THEN
        RAISE EXCEPTION 'Migration drift: object-write schema without history (%)', mismatch;
    END IF;
    IF FOUND THEN
        RAISE EXCEPTION 'Migration drift: missing or changed schema object %', mismatch;
    END IF;
END
$verify$;
