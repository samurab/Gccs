// Only new databases in the isolated PostgreSQL test service. Never reuse an existing database.
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { execFileSync, spawnSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { prepareMigrations } from "./prepare-migrations.mjs";

assert.ok(process.env.PGHOST === "127.0.0.1" || process.env.PGHOST?.startsWith("/"));
const script = readFileSync(process.argv[2], "utf8").replace(/^\uFEFF/, "");
const { predeploy, migrations } = prepareMigrations(script);
const bundle = predeploy + "\n" + migrations;
const protections = readFileSync(new URL("../../infra/database/customer-held-reference-protections.sql", import.meta.url), "utf8");
const protectionStep = migrations.indexOf(protections);
assert.ok(protectionStep > migrations.indexOf(script) && migrations.includes(script));
assert.ok(protectionStep + protections.length <= migrations.lastIndexOf("BEGIN READ ONLY;"));
const intent = "20261018171852_AddDurableObjectWriteIntents";
const start = script.lastIndexOf("START TRANSACTION;", script.indexOf(intent));
const end = script.indexOf("COMMIT;", script.lastIndexOf(intent)) + "COMMIT;".length;
assert.ok(start > 0 && end > start);
// Only the historical lineage through portal decisions may lack the restored migration.
const lastHistorical = script.lastIndexOf("20261230192000_AddPortalDecisions");
const historicalEnd = script.indexOf("COMMIT;", lastHistorical) + "COMMIT;".length;
assert.ok(lastHistorical > end && historicalEnd > lastHistorical);
const previous = script.slice(0, start) + script.slice(end, historicalEnd);
assert.throws(() => prepareMigrations(previous), /history/);
const history = 'SELECT "MigrationId" FROM gccs."__EFMigrationsHistory" ORDER BY 1';
const checksums = `SELECT md5(row_to_json(a)::text) FROM gccs.audit_log_entries a ORDER BY 1`;
const fixture = `
INSERT INTO gccs.tenants(id,name,status,data_posture,created_at)
VALUES ('00000000-0000-4000-a000-000000000001','Synthetic','Active','No-CUI',now());
INSERT INTO gccs.audit_log_entries(id,tenant_id,action,entity_type,entity_id,occurred_at,
    ip_address,user_agent,summary,metadata_json,correlation_id,event_type,result)
SELECT gen_random_uuid(),id,'Test','Test','Test',now(),'127.0.0.1','test','test','{}','test','test','test'
FROM gccs.tenants WHERE name='Synthetic';`;

function database() {
  const db = "migration_test_" + randomUUID().replaceAll("-", "");
  execFileSync("createdb", ["--template=template0", db]);
  return (input, error) => {
    const result = spawnSync("psql", ["-XqAt", "-v", "ON_ERROR_STOP=1", "-d", db],
      { input, encoding: "utf8", env: { ...process.env, PGOPTIONS: "-c client_min_messages=warning" } });
    if (result.error) throw result.error;
    if (error) {
      assert.notEqual(result.status, 0);
      assert.match(result.stderr, error);
    } else assert.equal(result.status, 0, result.stderr);
    return result.stdout.trim();
  };
}

const fresh = database();
fresh(bundle);
const expected = fresh(history);
assert.equal(fresh("SELECT gccs.external_reference_protections_ready()"), "t");
assert.ok(expected.includes(intent));
assert.equal(fresh("SELECT count(*) FROM gccs.external_reference_policies"), "0");
console.log("Fresh schema and disabled evidence policies passed");

const upgrade = database();
upgrade(previous + fixture);
const before = upgrade(checksums);
assert.match(before, /^[a-f0-9]{32}$/);
upgrade(bundle);
assert.equal(upgrade(history), expected);
assert.equal(upgrade(checksums), before);
console.log("Upgrade across historical gap preserved audit records");

const historical = database();
historical(script.slice(0, end) + fixture + `
INSERT INTO gccs.object_write_intents(id,tenant_id,actor_user_id,container,object_name,state,
  owner_id,generation,lease_until,resource_type,resource_id,created_at,updated_at)
SELECT gen_random_uuid(),id,gen_random_uuid(),'fixture','synthetic','Prepared',
  gen_random_uuid(),1,now(),'test',gen_random_uuid(),now(),now() FROM gccs.tenants WHERE name='Synthetic';`);
const snapshot = checksums + "; SELECT md5(row_to_json(i)::text) FROM gccs.object_write_intents i";
const original = historical(snapshot);
assert.equal(original.split("\n").length, 2);
for (let i = 0; i < 2; i++) {
  historical(bundle);
  assert.equal(historical(history), expected);
  assert.equal(historical(snapshot), original);
}
console.log("Historical upgrade and replay preserved populated intents and audit records");

function blocked(db, reason) {
  const original = db(history);
  const audit = db(checksums);
  db(predeploy, reason);
  assert.equal(db(history), original);
  assert.equal(db(checksums), audit);
}
fresh(`INSERT INTO gccs."__EFMigrationsHistory" VALUES ('20990101000000_Unknown','test')`);
blocked(fresh, /unknown, duplicate or non-contiguous/);
const extendedGap = database();
extendedGap(previous + script.slice(historicalEnd) + fixture);
blocked(extendedGap, /unknown, duplicate or non-contiguous/);
const partial = database();
partial(previous + fixture + "ALTER TABLE gccs.object_cleanup ADD expected_e_tag text;");
blocked(partial, /schema without history/);
const gap = database();
gap(previous.replace(/VALUES \('20261227010000_AddReferenceRequirements', '[^']+'\);/,
  "SELECT '20261227010000_AddReferenceRequirements', 'test' WHERE false;") + fixture);
blocked(gap, /unknown, duplicate or non-contiguous/);
console.log("Unknown history, gaps and partial schema blocked");

for (const [originalSql, driftedSql, reason] of [
  ["ADD expected_e_tag character varying(200)", "ADD expected_e_tag text", /expected_e_tag/],
  ['CREATE UNIQUE INDEX "IX_object_cleanup_object_write_intent_id"',
   'CREATE INDEX "IX_object_cleanup_object_write_intent_id"', /IX_object_cleanup_object_write_intent_id/],
  ["ck_contract_documents_intent_pair CHECK ((object_write_intent_id IS NULL) = (object_write_intent_tenant_id IS NULL))",
   "ck_contract_documents_intent_pair CHECK (true)", /ck_contract_documents_intent_pair/]
]) {
  const malformed = database();
  assert.ok(script.includes(originalSql));
  malformed(script.replace(originalSql, driftedSql) + fixture);
  blocked(malformed, reason);
}
console.log("Changed type, index uniqueness and check constraint blocked");

// A partial installation may reserve names without adding any intent columns.
for (const conflict of [
  'CREATE INDEX "IX_object_cleanup_object_write_intent_id" ON gccs.object_cleanup (id)',
  'ALTER TABLE gccs.contract_documents ADD CONSTRAINT ck_contract_documents_intent_pair CHECK (true)',
  "CREATE TYPE gccs.object_write_intents AS ENUM ('synthetic')"
]) {
  const collision = database();
  collision(previous + fixture + conflict + ";");
  blocked(collision, /schema without history/);
}
console.log("Index, constraint and type collisions blocked before migration");

// PostgreSQL requires all tables referencing an unlogged table to be unlogged too.
for (const ddl of [
  script.replace('CREATE TABLE IF NOT EXISTS gccs."__EFMigrationsHistory"',
    'CREATE UNLOGGED TABLE IF NOT EXISTS gccs."__EFMigrationsHistory"'),
  script.replaceAll("CREATE TABLE gccs.", "CREATE UNLOGGED TABLE gccs.")
]) {
  assert.notEqual(ddl, script);
  const unsafe = database();
  unsafe(ddl + fixture);
  blocked(unsafe, /nonpersistent/);
}
console.log("Unlogged migration history and object-write storage blocked");
