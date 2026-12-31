# Object-write migration reconciliation

The November 10 staging candidate at `e7776e43` included
`20261018171852_AddDurableObjectWriteIntents`. Later main builds omitted it.
The restored migration preserves its ID and forward operations. It owns compatibility
schema only. Current application models do not use the retired object-write workflow.
The migration has no destructive downgrade.

## What runs

- The API checks migration history and object-write definitions before and after EF migration, before catalog seeding.
- Staging builds the two release SQL files with `tools/release/prepare-migrations.mjs`.
  The first checks before the concurrent index step. The second checks before EF
  and after the customer-held evidence protections. The release workflow applies
  the same staged files in one psql session. The release and startup paths share
  a PostgreSQL advisory lock. A busy release lock stops the release.
- A fresh database and an ordered prefix of the migration inventory can advance.
  The one permitted historical gap is the object-write ID in the main lineage
  through `20261230192000_AddPortalDecisions`, with no conflicting object-write
  table, type, field, index or constraint names. EF adds the missing schema. An existing matching historical
  migration is left intact, including populated fields and audit records.
- The final history must contain all candidate IDs. The definition check covers
  the historical table fields, seven related nullable columns, foreign keys,
  key and check constraints, and indexes. The history and object-write tables
  must be permanent, logged tables. These checks are scoped to those definitions.
  It does not validate every database object, data value or privilege.
- Direct EF CLI commands, old release bundles and the pinned legacy rollback
  workflow do not acquire these safeguards automatically. Do not use those paths
  to work around a failed verification.

## Investigating a failure

1. Stop promotion or startup. Record the commit, environment and failed object
   or history check. Keep customer data and connection details out of logs.
2. Compare the candidate migration inventory with the ordered IDs in
   `gccs."__EFMigrationsHistory"` using a read-only connection. Inspect the
   affected catalog definitions against `infra/database/verify-migration-drift.sql`.
   Check the PostgreSQL major version and whether another release is running.
3. Preserve records, history and audit events. Never mark an ID applied by hand,
   remove a history entry, drop compatibility objects or disable the checks.
   A post-check failure can follow committed migrations. Inspect actual state
   before any retry. Escalate mismatches for a reviewed forward correction.
4. If an application rollback is necessary, separately validate compatibility
   of the previous application with the retained schema. Keep the database in
   place and follow the existing release approval process.

## Local verification

Use only a disposable local PostgreSQL test cluster with database creation
permission. Set PGHOST to its Unix socket directory or 127.0.0.1 and set PGPORT,
PGUSER and local authentication. Use a new output path. From the repository root run

```sh
dotnet tool restore
dotnet tool run dotnet-ef migrations script --idempotent --project src/Gccs.Infrastructure --startup-project apps/api --context GccsDbContext --output "$OUT/ef.sql"
node tools/release/test-migration-drift.mjs "$OUT/ef.sql"
```

Run `MigrationDriftGuardTests` with GCCS_TEST_POSTGRES_CONNECTION pointing
to the isolated local cluster. The tests create uniquely named databases
and leave them available for inspection. CI runs the checks on PostgreSQL 17.
