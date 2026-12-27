import assert from "node:assert/strict";
import fs from "node:fs";
import { fileURLToPath } from "node:url";
import { parse } from "yaml";
import { build, lint } from "./bench.mjs";
import { analyze, validate } from "./checker.mjs";
import { report } from "./report.mjs";

process.chdir(fileURLToPath(new URL(".", import.meta.url)));
const read = (f) => fs.readFileSync(f, "utf8");
const cases = parse(read("cases.yaml"));
const policy = parse(read("architecture.yaml"));
validate(policy);
const versions = JSON.parse(read("package.json")).devDependencies;
for (const [name, version] of Object.entries(versions)) {
  assert.equal(
    JSON.parse(read("node_modules/" + name + "/package.json")).version,
    version,
  );
}
const suite = build(cases, read("tsconfig.json"));
const fingerprint = suite.fingerprint();
const linted = await lint(suite);
assert.equal(suite.fingerprint(), fingerprint);
const rows = {};
for (const p of suite.probes) {
  const messages = linted[p.entry];
  const helpers = linted[p.id + "/helper.ts"] ?? [];
  const trace = analyze(suite, p.entry, policy);
  const status = {
    functional: messages.some((x) => x.rule.startsWith("functional/"))
      ? "block"
      : "pass",
    react: messages.some((x) => x.rule === "react-hooks/purity")
      ? "block"
      : "pass",
    ch: trace.status,
  };
  rows[p.id] = { ...p, status, messages, helpers, trace };
}
assert.equal(suite.fingerprint(), fingerprint);

// Verify the measurements independently of the report snapshots.
assert.equal(Object.keys(rows).length, 65);
assert.equal(rows["render-time"].status.react, "block");
assert.equal(rows["render-value"].status.react, "pass");
assert(
  rows["input-alias"].messages.some(
    (m) => m.rule === "functional/immutable-data",
  ),
);
assert(
  rows.log.messages.some(
    (m) => m.rule === "functional/no-expression-statements",
  ),
);
assert(
  rows["helper-input"].helpers.some(
    (m) => m.rule === "functional/immutable-data",
  ),
);
assert.deepEqual(rows["hidden-storage"].trace.findings[0].path, [
  "price",
  "rate",
  "read",
]);
assert.equal(
  rows["hidden-storage"].trace.findings[0].file,
  "hidden-storage/helper.ts",
);
assert.equal(rows["helper-input"].status.ch, "block");
assert.equal(rows["helper-local"].status.ch, "pass");
assert.equal(rows["clock-alias"].status.ch, "block");
assert.equal(rows["shadow-clock"].status.ch, "pass");
assert.equal(rows["event-later"].status.ch, "pass");
assert.equal(rows["same-name"].status.ch, "pass");
assert.equal(rows["pg-helper"].trace.findings[0].file, "pg-helper/helper.ts");
for (const r of Object.values(rows)) {
  if (r.group === "data") {
    assert.equal(
      r.status.ch,
      { pure: "pass", effect: "block", opaque: "review" }[r.truth],
      r.id,
    );
    if (r.truth === "effect")
      assert(
        r.trace.findings.some((x) =>
          /^(postgres|mongo|redis) · /.test(x.reason),
        ),
      );
  }
  if (r.group === "unknown") assert.equal(r.status.ch, "review", r.id);
  if (r.truth === "effect") assert.notEqual(r.status.ch, "pass", r.id);
  if (r.truth === "pure") assert.notEqual(r.status.ch, "block", r.id);
}
const limited = structuredClone(policy);
limited.traversal.maxDepth = 1;
assert.equal(
  analyze(suite, rows["import-clock"].entry, limited).status,
  "review",
);
const invalid = structuredClone(policy);
invalid.traversal.maxCalls = 0;
assert.throws(() => validate(invalid));
const alternate = structuredClone(policy);
delete alternate.drivers.postgres;
assert.equal(
  analyze(suite, rows["pg-select"].entry, alternate).status,
  "review",
);
assert.equal(
  analyze(suite, rows["mongo-read"].entry, alternate).status,
  "block",
);
assert.equal(suite.fingerprint(), fingerprint);

const results = report(rows, { fingerprint, versions });
fs.mkdirSync("results", { recursive: true });
for (const [name, data] of Object.entries(results)) {
  if (process.argv.includes("--check"))
    assert.equal(
      read("results/" + name) === data,
      true,
      "Result drift: " + name,
    );
  else fs.writeFileSync("results/" + name, data);
}
console.log("Verified 65 probes and controls. No fixture was executed.");
console.log(results["outcomes.md"].split("## Individual")[0]);
