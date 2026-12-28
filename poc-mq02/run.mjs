import assert from "node:assert/strict";
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { compile } from "./contracts.mjs";
import { rollout } from "./rollout.mjs";
import fixtures from "./fixtures.mjs";

// Reuse only identical role + document combinations. No labels are sent to the checker.
const cache = new Map();
async function load(doc, role) {
  const key = JSON.stringify([role, doc]);
  if (!cache.has(key)) cache.set(key, await compile(doc, role));
  return cache.get(key);
}
const phases = ["baseline", "producer-first", "consumer-first", "target"];
const verdicts = ["pass", "block", "review", "check-failed"];
const rows = [];
assert.equal(new Set(fixtures.map((f) => f.id)).size, fixtures.length);

for (const { id, docs, expect, reason } of fixtures) {
  const report = await rollout(docs, load);
  if (expect === "check-failed") {
    assert.deepEqual(
      report,
      { status: "check-failed", document: "producerV2", reason },
      id,
    );
    rows.push({ id, ...report });
    continue;
  }
  const { status, removed, results } = report;
  assert.ok(results, id + " " + report.reason);
  assert.deepEqual(
    results.map((r) => r.phase),
    phases,
    id,
  );
  const expected =
    expect === "review" ? Array(4).fill("pass") : expect.split(" ");
  assert.deepEqual(
    results.map((r) => r.status),
    expected,
    id,
  );
  assert.equal(
    status,
    expected.includes("block")
      ? "block"
      : expected.includes("review") || expect === "review"
        ? "review"
        : "pass",
    id,
  );
  if (id === "removed-subscription")
    assert.equal(removed[0]?.event, "order.cancelled");
  const findings = [];
  for (const { phase, events } of results) {
    const sender = await load(
      ["baseline", "consumer-first"].includes(phase)
        ? docs.producerV1
        : docs.producerV2,
      "send",
    );
    const receiver = await load(
      ["baseline", "producer-first"].includes(phase)
        ? docs.consumerV1
        : docs.consumerV2,
      "receive",
    );
    assert.deepEqual(
      events.map((e) => JSON.stringify(e.route)),
      [...receiver.keys()],
      id,
    );
    for (const event of events) {
      if (event.status === "pass") continue;
      const key = JSON.stringify(event.route);
      const writer = sender.get(key),
        reader = receiver.get(key);
      if (event.reason === "schema") {
        // Replay the whole witness and independently check the failing section.
        const actual = JSON.parse(JSON.stringify(event.witness));
        for (const part of ["headers", "payload"]) {
          assert.equal(writer.validate[part](actual[part]), true, id);
          assert.equal(
            reader.validate[part](actual[part]),
            part !== event.section,
            id,
          );
        }
        if (event.source === "generated") {
          assert.ok(
            writer.examples.every(
              (e) =>
                reader.validate.headers(e.headers) &&
                reader.validate.payload(e.payload),
            ),
            id,
          );
        }
      } else if (event.reason === "missing-route") {
        assert.equal(writer, undefined, id);
      } else if (event.reason === "awaiting-producer") {
        assert.equal(phase, "consumer-first", id);
        assert.equal(writer, undefined, id);
        assert.ok((await load(docs.producerV2, "send")).has(key), id);
      } else assert.equal(event.reason, "unproven", id);
      findings.push({ phase, ...event });
    }
  }
  rows.push({
    id,
    status,
    phases: Object.fromEntries(results.map((r) => [r.phase, r.status])),
    removed,
    findings,
  });
}
const counts = Object.fromEntries(
  verdicts.map((v) => [v, rows.filter((r) => r.status === v).length]),
);
const summary =
  rows.length +
  " scenarios · " +
  Object.entries(counts)
    .map(([k, n]) => n + " " + k)
    .join(" · ");
const generated = rows.filter((r) =>
  r.findings?.some((e) => e.source === "generated"),
).length;
const hidden = rows.filter(
  (r) =>
    r.status === "block" &&
    r.phases.baseline === "pass" &&
    r.phases.target === "pass",
).length;
const md = [
  "# POC-MQ02 · Rolling deployment results",
  "",
  "[Method](../README.md) · [Scenarios](../fixtures.mjs) · [Evidence](evidence.json)",
  "",
  summary,
  "",
  hidden +
    " blocked scenarios passed both the baseline and target checks. Cross-version checks exposed the incompatibility.",
  "In " +
    generated +
    " scenarios a generated message exposed a mismatch that the supplied examples for that route and phase missed.",
  "",
  "| Scenario | Baseline | Producer first | Consumer first | Target | Overall | First finding |",
  "|---|---|---|---|---|---|---|",
  ...rows.map((r) => {
    const hit = r.findings?.[0];
    return (
      "| " +
      [
        r.id,
        ...phases.map((k) => r.phases?.[k] ?? "—"),
        r.status,
        r.reason ??
          (hit
            ? [hit.section, hit.keyword ?? hit.reason].filter(Boolean).join(" ")
            : r.removed.length
              ? "subscription removed"
              : "—"),
      ].join(" | ") +
      " |"
    );
  }),
  "",
].join("\n");
const mode = process.argv[2];
if (mode === "--write") mkdirSync("results", { recursive: true });
else assert.equal(mode, "--check");
for (const [name, body] of Object.entries({
  "evidence.json":
    JSON.stringify({ counts, hidden, generated, rows }, null, 2) + "\n",
  "outcomes.md": md,
})) {
  if (mode === "--write") writeFileSync("results/" + name, body);
  else
    assert.ok(
      readFileSync("results/" + name, "utf8") === body,
      "Stale report " + name,
    );
}
console.log(summary);
