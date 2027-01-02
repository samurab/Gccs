-- Both migration paths hold the same session advisory lock. Never replace an unexpected writer.
DO $install$
BEGIN
    IF to_regprocedure('gccs.preserve_identity_link_history()') IS NULL THEN
        CREATE FUNCTION gccs.preserve_identity_link_history() RETURNS trigger LANGUAGE plpgsql
            AS $body$BEGIN RAISE EXCEPTION 'Identity link history is immutable'; END;$body$;
        CREATE TRIGGER preserve_identity_link_history
            BEFORE UPDATE OR DELETE OR TRUNCATE ON gccs.identity_link_events
            FOR EACH STATEMENT EXECUTE FUNCTION gccs.preserve_identity_link_history();
    END IF;

    IF NOT EXISTS (SELECT FROM pg_catalog.pg_trigger WHERE tgrelid = 'gccs.single_owner_events'::regclass
                   AND tgname = 'preserve_single_owner_history') THEN
        CREATE TRIGGER preserve_single_owner_history
            BEFORE UPDATE OR DELETE OR TRUNCATE ON gccs.single_owner_events
            FOR EACH STATEMENT EXECUTE FUNCTION gccs.preserve_identity_link_history();
    END IF;

    IF NOT EXISTS (
        SELECT FROM pg_catalog.pg_trigger t JOIN pg_catalog.pg_class c ON c.oid = t.tgrelid
        WHERE t.tgrelid = 'gccs.single_owner_events'::regclass AND c.relpersistence = 'p' AND c.relkind = 'r'
          AND t.tgname = 'preserve_single_owner_history'
          AND t.tgfoid = 'gccs.preserve_identity_link_history()'::regprocedure
          AND t.tgenabled IN ('O','A') AND t.tgtype = 58 AND t.tgqual IS NULL AND t.tgattr = ''::int2vector
    ) THEN
        RAISE EXCEPTION 'Single operator journal protection missing or changed';
    END IF;

    IF NOT EXISTS (
        SELECT FROM pg_catalog.pg_trigger t
        JOIN pg_catalog.pg_proc f ON f.oid = t.tgfoid
        JOIN pg_catalog.pg_language l ON l.oid = f.prolang
        JOIN pg_catalog.pg_class c ON c.oid = t.tgrelid
        WHERE t.tgrelid = 'gccs.identity_link_events'::regclass
          AND c.relpersistence = 'p' AND c.relkind = 'r'
          AND t.tgname = 'preserve_identity_link_history'
          AND t.tgfoid = 'gccs.preserve_identity_link_history()'::regprocedure
          AND t.tgenabled IN ('O','A') AND t.tgtype = 58 AND t.tgqual IS NULL
          AND t.tgattr = ''::int2vector AND l.lanname = 'plpgsql'
          AND f.prosrc = $body$BEGIN RAISE EXCEPTION 'Identity link history is immutable'; END;$body$
    ) THEN
        RAISE EXCEPTION 'Identity link journal protection missing or changed';
    END IF;
END
$install$;
