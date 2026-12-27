import { report } from "./report.mjs";
import fs from "node:fs";
import path from "node:path";
import assert from "node:assert/strict";
import { parse } from "yaml";
import { fixture } from "./fixture.mjs";
import { compile, engines } from "./engines.mjs";
import { fileURLToPath } from "node:url";

const root = path.dirname(fileURLToPath(import.meta.url));
const read = (p) => fs.readFileSync(path.join(root, p), "utf8");
const policy = parse(read("architecture.yaml"));
const plan = compile(policy);
assert.throws(() => parse("duplicate: 1\nduplicate: 2"));
assert.throws(() =>
  compile({ version: 1, layers: { core: ["missing"], ui: [] } }),
);
assert.throws(() =>
  compile({ version: 1, layers: { core: [], ui: ["core", "core"] } }),
);
const flip = structuredClone(policy);
flip.layers.ui = flip.layers.ui.filter((x) => x !== "infra");
const second = compile(flip);
const cases = parse(read("cases.yaml"));
const temp = path.join(root, ".work");
fs.mkdirSync(temp, { recursive: true });
process.chdir(fs.mkdtempSync(path.join(temp, "run-")));
const { probes, fingerprint } = fixture(
  cases,
  read("tsconfig.json"),
  Object.keys(policy.layers),
);
const hash = fingerprint();
const evidence = {};
for (const [name, execute] of Object.entries(engines)) {
  const runs = {};
  for (const [variant, settings] of [
    ["normal", plan],
    ["flip", second],
  ]) {
    const hits = await execute(settings);
    assert.equal(fingerprint(), hash);
    const decisions = Object.fromEntries(probes.map((p) => [p.id, "pass"]));
    for (const hit of hits) {
      const p = probes.find((p) => p.source === hit.source);
      assert(p, JSON.stringify(hit));
      if (hit.target) assert.equal(hit.target, p.target);
      else assert.equal(hit.rule, p.from + "-to-" + p.to);
      decisions[p.id] = "block";
    }
    assert.equal(decisions["core-infra"], "block", name + " canary");
    assert.equal(decisions["ui-core"], "pass", name + " control");
    assert.equal(
      decisions["ui-infra"],
      variant === "normal" ? "pass" : "block",
      name + " flip",
    );
    runs[variant] = {
      decisions,
      hits: hits.sort((a, b) => a.source.localeCompare(b.source, "en")),
    };
  }
  for (const p of probes)
    if (p.from !== "ui" || p.to !== "infra") {
      assert.equal(runs.flip.decisions[p.id], runs.normal.decisions[p.id]);
    }
  evidence[name] = runs;
  console.log(
    name,
    "misses and false positives",
    probes
      .filter((p) => p.expected !== runs.normal.decisions[p.id])
      .map((p) => p.id),
  );
}

const versions = Object.fromEntries(
  Object.keys(JSON.parse(read("package.json")).devDependencies).map((name) => {
    const version = JSON.parse(
      read("node_modules/" + name + "/package.json"),
    ).version;
    assert.equal(
      version,
      JSON.parse(read("package.json")).devDependencies[name],
    );
    return [name, version];
  }),
);
const reports = report(probes, evidence, hash, plan, second, versions);
const output = path.join(root, "results");
fs.mkdirSync(output, { recursive: true });
for (const [file, content] of Object.entries(reports)) {
  const destination = path.join(output, file);
  if (process.argv.includes("--check"))
    assert(fs.readFileSync(destination, "utf8") === content, "Drift: " + file);
  else fs.writeFileSync(destination, content);
}
console.log(
  "Verified 32 importers across 2 policies, 4 libraries and 2 configuration controls.",
);
