import assert from "node:assert/strict";

export function report(probes, evidence, hash, plan, second, versions) {
  const json = (x) => JSON.stringify(x, null, 2) + "\n";
  const names = Object.keys(evidence);
  const primary = names.slice(0, 4);
  const expected = probes.filter((p) => p.expected === "block").length;
  const controls = probes.length - expected;
  assert.equal(expected, 20);
  assert.equal(controls, 12);
  const percent = (n, d) => ((100 * n) / d).toFixed(1) + "%";
  const table = [
    "# POC-07 · TypeScript architecture checks",
    "",
    "[Protocol](../README.md) · [Per-case CSV](decisions.csv) · [Evidence](evidence.json) · [Generated rules](plans.json)",
    "",
    "One compiler-checked TypeScript project, " +
      expected +
      " forbidden edges and " +
      controls +
      " allowed controls. Results count importer files. Only the normal policy contributes to the rates.",
    "",
    "| Engine or configuration | TP | FN | TN | FP | Detection | Miss rate | False alarm rate |",
    "|---|---:|---:|---:|---:|---:|---:|---:|",
  ];
  const misses = [];
  const counts = {};
  for (const name of names) {
    const actual = evidence[name].normal.decisions;
    const fn = probes.filter(
      (p) => p.expected === "block" && actual[p.id] === "pass",
    );
    const fp = probes.filter(
      (p) => p.expected === "pass" && actual[p.id] === "block",
    );
    const tp = expected - fn.length;
    const tn = controls - fp.length;
    counts[name] = { tp, fn: fn.length, tn, fp: fp.length };
    table.push(
      "| " +
        [
          name,
          tp,
          fn.length,
          tn,
          fp.length,
          percent(tp, expected),
          percent(fn.length, expected),
          percent(fp.length, controls),
        ].join(" | ") +
        " |",
    );
    if (fn.length)
      misses.push(
        "- " + name + " missed " + fn.map((p) => p.id).join(", ") + ".",
      );
    if (fp.length)
      misses.push(
        "- " +
          name +
          " falsely blocked " +
          fp.map((p) => p.id).join(", ") +
          ".",
      );
  }
  table.push(
    "",
    "The last two rows are configuration controls for the same engines.",
    "",
    "## Disagreements",
    "",
    ...misses,
    "",
    "## Policy-only change",
    "",
    "The second pass removes ui → infra. The files and tsconfig have the same digest in every run.",
    "",
    "| Importer | " + primary.join(" | ") + " |",
    "|---|---|---|---|---|",
  );
  for (const p of probes.filter((p) => p.from === "ui" && p.to === "infra")) {
    table.push(
      "| " +
        p.id +
        " | " +
        primary
          .map((n) => {
            const { normal, flip } = evidence[n];
            return normal.decisions[p.id] + " → " + flip.decisions[p.id];
          })
          .join(" | ") +
        " |",
    );
  }
  table.push(
    "",
    "## Generated policy size",
    "",
    "Compact UTF-8 JSON bytes describe the plan passed to each adapter. They exclude the adapter code and third-party packages.",
    "",
    "| Adapter | Denied layer pairs | Normal bytes | Flipped bytes |",
    "|---|---:|---:|---:|",
  );
  for (const [n, p] of Object.entries(plan))
    table.push(
      "| " +
        [
          n,
          plan.archunit.length,
          Buffer.byteLength(JSON.stringify(p)),
          Buffer.byteLength(JSON.stringify(second[n])),
        ].join(" | ") +
        " |",
    );
  table.push(
    "",
    "## Decisions by importer",
    "",
    "| Case | Expected | " + primary.join(" | ") + " |",
    "|---|---|---|---|---|---|",
  );
  const csv = [["policy", "case", "source", "target", "expected", ...names]];
  for (const p of probes) {
    table.push(
      "| " +
        [
          p.id,
          p.expected,
          ...primary.map((n) => evidence[n].normal.decisions[p.id]),
        ].join(" | ") +
        " |",
    );
    for (const variant of ["normal", "flip"]) {
      const truth =
        variant === "flip" && p.from === "ui" && p.to === "infra"
          ? "block"
          : p.expected;
      csv.push([
        variant,
        p.id,
        p.source,
        p.target,
        truth,
        ...names.map((n) => evidence[n][variant].decisions[p.id]),
      ]);
    }
  }
  return {
    "outcomes.md": table.join("\n") + "\n",
    "decisions.csv": csv.map((row) => row.join(",")).join("\n") + "\n",
    "plans.json": json({ normal: plan, flip: second }),
    "evidence.json": json({
      fixtureSHA256: hash,
      versions,
      counts,
      runs: evidence,
    }),
  };
}
