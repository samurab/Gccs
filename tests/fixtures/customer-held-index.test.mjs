// Standalone synthetic contractor exercise. No FeDril client, network or persistence.
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import test from "node:test";

const retained = randomUUID();
const current = randomUUID();
const rows = [
  { code: retained, document: "sample", version: "3.0", active: true, readable: true },
  { code: current, document: "sample", version: "4.0", active: true, readable: true },
];

function lookup(index, code) {
  const matches = index.filter(row => row.code === code);
  if (matches.length !== 1 || !matches[0].active || !matches[0].readable) return null;
  return matches[0].version;
}

test("one file has separate immutable retained and current mappings", () => {
  assert.equal(lookup(rows, retained), "3.0");
  assert.equal(lookup(rows, current), "4.0");
  assert.equal(lookup(rows, retained.slice(1)), null);
  assert.equal(lookup(rows, randomUUID()), null);
});

test("ambiguous, retired and inaccessible rows never fall back to current", () => {
  assert.equal(lookup([...rows, { ...rows[1], code: retained }], retained), null);
  assert.equal(lookup([{ ...rows[0], active: false }, rows[1]], retained), null);
  assert.equal(lookup([{ ...rows[0], readable: false }, rows[1]], retained), null);
});
