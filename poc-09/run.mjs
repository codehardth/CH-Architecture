import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { createHash } from "node:crypto";
import assert from "node:assert/strict";
import {
  read,
  yaml,
  edit,
  validate,
  diff,
  wire,
  prepare,
  compile,
  verdict,
} from "./engine.mjs";

const root = fileURLToPath(new URL(".", import.meta.url));
const codes = { pass: 0, block: 1, "check-failed": 2, review: 3 };
const digest = (s) => createHash("sha256").update(s).digest("hex");
const json = (x) => JSON.stringify(x, null, 2) + "\n";
function watch(base, next, policy) {
  const order = (doc) =>
    doc.paths["/orders"]?.post?.responses?.["201"]?.content?.[
      "application/json"
    ]?.schema?.properties;
  return policy.watchResponseProperties.filter((k) => {
    assert(Object.hasOwn(order(base), k), "Unknown watched field " + k);
    return order(next) && !Object.hasOwn(order(next), k);
  });
}

async function inspect(policy, targets) {
  assert.equal(policy.version, 1);
  assert.equal(policy.severity.ERR, "block");
  assert(["review", "block"].includes(policy.severity.WARN));
  assert(policy.requests.length > 0 && policy.responses.length > 0);
  const original = yaml(policy.baseline);
  const before = await validate(original);
  const source = read(policy.consumer);
  fs.mkdirSync(".work", { recursive: true });
  const dir = fs.mkdtempSync(path.resolve(".work/run-"));
  const baseFile = await prepare(dir, "base", original, source);
  const rows = {};
  const names = ["base"];
  for (const [name, { spec, response }] of Object.entries(targets)) {
    assert.match(name, /^[a-z][a-z0-9-]*$/);
    assert(!["base", "constructor"].includes(name));
    let after;
    try {
      after = await validate(spec);
    } catch (error) {
      rows[name] = {
        failure: error.message
          .split("\n")
          .map((l) => l.trim())
          .filter(Boolean)
          .slice(0, 2)
          .join(" "),
      };
      continue;
    }
    const file = await prepare(dir, name, spec, source);
    names.push(name);
    rows[name] = {
      hash: digest(read(file)),
      diff: diff(baseFile, file),
      wire: wire(before, after, policy, response),
      watch: watch(before, after, policy),
    };
  }
  const diagnostics = compile(dir, names);
  assert.deepEqual(
    diagnostics.base,
    [],
    "Consumer does not compile against baseline",
  );
  for (const [name, row] of Object.entries(rows)) {
    if (!row.failure) row.compiler = diagnostics[name];
    row.status = verdict(row, policy.severity);
  }
  return { baseHash: digest(read(baseFile)), clientHash: digest(source), rows };
}

function summarize(evidence) {
  const { rows } = evidence;
  const counts = Object.fromEntries(
    Object.keys(codes).map((k) => [
      k,
      Object.values(rows).filter((r) => r.status === k).length,
    ]),
  );
  const lines = [
    "# POC-09 · REST contract evidence",
    "",
    "[Protocol](../README.md) · [Fixtures](../cases.yaml) · [Full evidence](evidence.json)",
    "",
    "The unchanged v1 client was type-checked against each valid provider. A dash means no finding from that check. Invalid documents are not scored as compatible.",
    "",
    Object.entries(counts)
      .map(([k, v]) => v + " " + k)
      .join(" · "),
    "",
    "| Change | Verdict | oasdiff rules | Client errors | JSON witness | Watched field |",
    "|---|---|---|---|---|---|",
  ];
  const compact = (xs) => [...new Set(xs)].join(", ") || "—";
  for (const [key, row] of Object.entries(rows)) {
    lines.push(
      "| " +
        [
          key,
          row.status,
          ...(row.failure
            ? ["validation failed", "n/a", "n/a", "n/a"]
            : [
                compact(row.diff.map((f) => f.id)),
                compact(row.compiler.map((f) => f.code)),
                compact(row.wire.map((f) => f.step)),
                compact(row.watch),
              ]),
        ].join(" | ") +
        " |",
    );
  }
  return {
    "outcomes.md": lines.join("\n") + "\n",
    "evidence.json": json(evidence),
  };
}

async function suite(mode) {
  const policy = yaml("architecture.yaml"),
    base = yaml(policy.baseline);
  const fixtures = yaml("cases.yaml");
  const proposals = Object.fromEntries(
    Object.entries(fixtures).map(([k, v]) => [
      k,
      { spec: edit(base, v), response: v.response },
    ]),
  );
  const evidence = await inspect(policy, proposals);
  const r = evidence.rows;
  assert.equal(Object.keys(r).length, 30);
  for (const [name, x] of Object.entries(r)) {
    assert.equal(x.status, fixtures[name].expect, name + " " + json(x));
  }
  assert.equal(r.unchanged.hash, evidence.baseHash);
  assert.equal(r["implementation-drift"].hash, evidence.baseHash);
  assert.equal(r["implementation-drift"].wire[0].step, "provider-drift");
  assert.equal(r["rename-operation"].diff.length, 0);
  assert.equal(r["rename-operation"].compiler[0].code, "TS2339");
  assert.equal(r["raise-input-min"].compiler.length, 0);
  assert.equal(r["raise-input-min"].wire[0].step, "candidate-rejects-request");
  assert.equal(
    r["negative-output"].wire[0].step,
    "old-client-rejects-response",
  );
  assert.equal(r["drop-unconsumed"].compiler.length, 0);
  assert(r["drop-unconsumed"].diff.some((d) => d.level === "ERR"));
  assert.equal(r["drop-optional-output"].watch[0], "tracking");
  assert.equal(
    verdict({ ...r["drop-optional-output"], watch: [] }, policy.severity),
    "pass",
  );
  assert(r["external-ref"].failure.includes("external reference"));
  assert(r["invalid-ref"].failure.includes("Missing"));
  assert(r["duplicate-operation"].failure.includes("duplicate operationId"));
  const reports = summarize(evidence);
  fs.mkdirSync("results", { recursive: true });
  for (const [file, content] of Object.entries(reports)) {
    if (mode === "--check")
      assert(read("results/" + file) === content, "Evidence drift: " + file);
    else fs.writeFileSync("results/" + file, content);
  }
  console.log("30 outcomes matched. " + reports["outcomes.md"].split("\n")[6]);
}

const args = process.argv.slice(2);
try {
  if (
    args[0] === "--candidate" &&
    (args.length === 2 || (args.length === 4 && args[2] === "--response"))
  ) {
    const spec = yaml(args[1]),
      response = args[3] ? yaml(args[3]) : undefined;
    process.chdir(root);
    const { rows } = await inspect(yaml("architecture.yaml"), {
      candidate: { spec, response },
    });
    console.log(json(rows.candidate));
    process.exitCode = codes[rows.candidate.status];
  } else {
    assert(
      !args.length || (args.length === 1 && args[0] === "--check"),
      "Use --check or --candidate spec.yaml [--response sample.json]",
    );
    process.chdir(root);
    await suite(args[0]);
  }
} catch (error) {
  console.error(json({ status: "check-failed", message: error.message }));
  process.exitCode = 2;
}
