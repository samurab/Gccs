import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { spawnSync } from "node:child_process";

function workflow(name) {
  return readFileSync(new URL(`../../.github/workflows/${name}.yml`, import.meta.url), "utf8");
}

function step(text, name) {
  const body = text.split(`- name: ${name}\n`)[1].split("        run: |\n")[1];
  return body.match(/^(?:          [^\n]*\n?)+/)[0].replace(/^          /gm, "");
}

// Run only the selected shell blocks. Supply no cloud credentials or provider clients.
function run(script, env) {
  const result = spawnSync("bash", ["-e", "-c", script], {
    encoding: "utf8", env: { PATH: process.env.PATH, ...env }
  });
  assert.ifError(result.error);
  return result;
}

const api = workflow("task-api-compatibility-observation");
const query = step(api, "Query compatibility events and create retirement evidence")
  .replace('> "$RUNNER_TEMP/task-api-retirement-evidence.json"', "");
const table = {
  columns: [{ name: "legacyUsageCount" }, { name: "collectorCoverageBuckets" }],
  rows: [[0, 55]]
};

function observe(response, target = "test-app") {
  return run(`az() {
    [[ " $* " == *" --offset 30d "* && " $* " == *" --app test-app "* ]] || return 2
    printf '%s' "$RESPONSE"
  }
  ${query}`, {
    PRODUCTION_RESOURCE_GROUP: "test-group", APPLICATION_INSIGHTS_APP_NAME: target,
    RESPONSE: JSON.stringify(response)
  });
}

test("observation uses deployment target and requires both coverage and zero usage", () => {
  assert.match(api, /APPLICATION_INSIGHTS_APP_NAME: \$\{\{ vars.PRODUCTION_APP_INSIGHTS_NAME \}\}/);
  for (const [legacy, coverage, eligible] of [[0, 0, false], [0, 54, false], [0, 55, true], [0, 61, true], [1, 60, false]]) {
    const result = observe({ tables: [{ ...table, rows: [[legacy, coverage]] }] });
    assert.equal(result.status, eligible ? 0 : 1, result.stderr);
    const evidence = JSON.parse(result.stdout.split("::error::")[0]);
    assert.equal(evidence.eligibleForBreakingRemoval, eligible);
    assert.equal(evidence.collectorCoverageBuckets, coverage);
    assert.equal(evidence.legacyUsageCount, legacy);
    assert.equal(evidence.containsCui, false);
  }
  assert.notEqual(observe({ tables: [table] }, "").status, 0);
});

test("invalid or partial results never produce retirement evidence", () => {
  for (const response of [
    {}, { error: {}, tables: [table] }, { tables: [table, table] },
    { tables: [{ ...table, columns: [...table.columns].reverse() }] },
    ...[[], [[0]], [[null, 55]], [[0, 62]], [[-1, 55]], [[0, 55.5]], [["0", 55]], [[0, 55], [1, 55]]]
      .map(rows => ({ tables: [{ ...table, rows }] }))
  ]) {
    const result = observe(response);
    assert.equal(result.status, 1);
    assert.match(result.stdout, /^::error::Invalid/);
    assert.doesNotMatch(result.stdout, /eligibleForBreakingRemoval/);
  }
});

const drift = workflow("production-infrastructure-drift");
const preflight = step(drift, "Require approved production state baseline");
const required = [
  "ARM_CLIENT_ID", "ARM_TENANT_ID", "ARM_SUBSCRIPTION_ID", "TF_VAR_alert_email_address",
  "TF_VAR_production_service_plan_id", "PRODUCTION_TF_STATE_RESOURCE_GROUP",
  "PRODUCTION_TF_STATE_STORAGE_ACCOUNT", "PRODUCTION_TF_STATE_CONTAINER", "PRODUCTION_TF_STATE_KEY"
];
const configured = Object.fromEntries(required.map(key => [key, "private-test-value"]));

test("preflight reports all missing keys without bypassing approval or logging values", () => {
  const blocked = run(preflight, {});
  assert.equal(blocked.status, 1);
  assert.match(blocked.stdout, /Production drift detection is blocked/);
  for (const key of required) assert.ok(blocked.stdout.includes(key));
  assert.equal(run(preflight, configured).status, 1);
  const ready = { ...configured, PRODUCTION_TERRAFORM_STATE_READY: "true" };
  for (const key of required) {
    const result = run(preflight, { ...ready, [key]: " " });
    assert.equal(result.status, 1);
    assert.doesNotMatch(result.stdout, /private-test-value/);
  }
  assert.equal(run(preflight, ready).status, 0);
});

test("only a clean Terraform plan succeeds", () => {
  assert.match(drift, /terraform_wrapper: false/);
  assert.doesNotMatch(drift, /\bapply\b/);
  const plan = step(drift, "Fail on configuration drift");
  for (const [code, message] of [[0, /No production/], [1, /plan failed/], [2, /differs/]]) {
    const result = run(`terraform() { return ${code}; }\n${plan}`, { RUNNER_TEMP: "/unused" });
    assert.equal(result.status, code === 0 ? 0 : 1);
    assert.match(result.stdout, message);
  }
});
