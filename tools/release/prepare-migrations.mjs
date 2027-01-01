import { mkdirSync, readFileSync, readdirSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { pathToFileURL } from "node:url";

const read = path => readFileSync(new URL(path, import.meta.url), "utf8");
const database = "../../infra/database/";
const sources = readdirSync(new URL("../../src/Gccs.Infrastructure/Persistence/Migrations/", import.meta.url))
  .filter(name => /^\d{14}_\w+\.cs$/.test(name)).map(name => name.slice(0, -3)).sort();

export function prepareMigrations(script) {
  const ids = Array.from(script.matchAll(
    /INSERT INTO gccs\."__EFMigrationsHistory" \("MigrationId", "ProductVersion"\)\s+VALUES \('(\d{14}_\w+)',/g
  ), match => match[1]);
  if (ids.length !== sources.length || ids.some((id, i) => id !== sources[i]) ||
      !ids.includes("20261018171852_AddDurableObjectWriteIntents") ||
      !ids.includes("20261230192000_AddPortalDecisions")) {
    throw new Error("Generated EF history does not match the ordered migration sources");
  }
  const template = read(database + "verify-migration-drift.sql");
  const verify = final => "BEGIN READ ONLY;\n" + template.replace("/*MIGRATION_IDS*/", ids.map(id => "'" + id + "'").join(",\n"))
    .replace("/*FINAL_CHECK*/", String(final)) + "COMMIT;\n";
  // One psql session owns the lock until it exits, including the concurrent index step.
  const lock = `DO $lock$
BEGIN
    IF NOT pg_try_advisory_lock(183665112, 1) THEN
        RAISE EXCEPTION 'Another release migration is running';
    END IF;
END
$lock$;
`;
  return {
    predeploy: lock + verify(false) + read(database + "predeploy-compliance-task-search-index.sql"),
    migrations: verify(false) + script.replace(/^\uFEFF/, "") + "\n" +
      read(database + "identity-link-protections.sql") + "\n" + read(database + "customer-held-reference-protections.sql") + "\n" + verify(true)
  };
}

if (process.argv[1] && pathToFileURL(process.argv[1]).href === import.meta.url) {
  const [, , input, directory] = process.argv;
  const bundle = prepareMigrations(readFileSync(input, "utf8"));
  mkdirSync(directory, { recursive: true });
  writeFileSync(join(directory, "001-predeploy-compliance-task-search-index.sql"), bundle.predeploy, { flag: "wx" });
  writeFileSync(join(directory, "002-ef-core-migrations.sql"), bundle.migrations, { flag: "wx" });
}
