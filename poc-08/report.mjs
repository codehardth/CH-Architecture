const tools = ["functional", "react", "ch"];
const labels = ["ESLint Functional", "React Hooks purity", "CH candidate"];
function counts(data, key, truth) {
  return ["block", "review", "pass"].map(
    (status) =>
      data.filter((r) => r.truth === truth && r.status[key] === status).length,
  );
}
const sum = (ns) => ns.reduce((a, b) => a + b, 0);

export function report(rows, meta) {
  const all = Object.values(rows);
  const core = all.filter((r) => r.group === "core"),
    react = all.filter((r) => r.group === "react");
  const frontend = [...core, ...react];
  const out = [
    "# POC-08 · Frontend purity",
    "",
    "[Method](../README.md) · [Inputs](../cases.yaml) · [Decisions](decisions.csv) · [Diagnostic traces](evidence.json)",
    "",
    "## Frontend results",
    "",
    "B/R/P counts block, review and pass in that order. The block rate divides blocked effects by all labeled effects. Pure blocks are false alarms under the fixture definitions. An ESLint pass means silence from the selected rules in the entry file.",
    "",
    "| Slice | Tool | Effects B/R/P | Effect block rate | Pure B/R/P |",
    "|---|---|---:|---:|---:|",
  ];
  for (const [slice, data] of [
    ["All frontend", frontend],
    ["Core", core],
    ["React", react],
  ]) {
    for (const [i, key] of tools.entries()) {
      const effects = counts(data, key, "effect"),
        pure = counts(data, key, "pure");
      out.push(
        "| " +
          [
            slice,
            labels[i],
            effects.join(" / "),
            ((100 * effects[0]) / sum(effects)).toFixed(1) + "%",
            pure.join(" / "),
          ].join(" | ") +
          " |",
      );
    }
  }
  out.push(
    "",
    "## Outside the frontend rates",
    "",
    "The five opaque probes have no known effect label. The eleven database probes include seven Node driver calls, three pure controls and one unresolved interface.",
    "",
    "| Slice | CH block | CH review | CH pass |",
    "|---|---:|---:|---:|",
  );
  for (const [title, group, truth] of [
    ["Opaque", "unknown", "opaque"],
    ["Driver calls", "data", "effect"],
    ["Data controls", "data", "pure"],
    ["Repository interface", "data", "opaque"],
  ]) {
    out.push(
      "| " +
        [
          title,
          ...counts(
            all.filter((r) => r.group === group),
            "ch",
            truth,
          ),
        ].join(" | ") +
        " |",
    );
  }
  out.push(
    "",
    "## Individual decisions",
    "",
    "Trace paths follow the first highest-severity CH finding. Separate ESLint helper diagnostics are in the JSON file.",
    "",
    "| Slice | Probe | Truth | Functional | React purity | CH | CH evidence |",
    "|---|---|---|---|---|---|---|",
  );
  const csv = [
    [
      "slice",
      "probe",
      "truth",
      ...tools,
      "helperFunctionalHits",
      "helperReactHits",
    ],
  ];
  for (const r of all) {
    const cols = [r.group, r.id, r.truth, ...tools.map((k) => r.status[k])];
    const f = r.trace.findings.find((x) => x.status === r.status.ch);
    const trail = f ? f.path.join(" → ") + " · " + f.reason : "—";
    out.push("| " + [...cols, trail].join(" | ") + " |");
    csv.push([
      ...cols,
      ...["functional/", "react-hooks/"].map(
        (k) => r.helpers.filter((m) => m.rule.startsWith(k)).length,
      ),
    ]);
  }
  return {
    "outcomes.md": out.join("\n") + "\n",
    "decisions.csv": csv.map((row) => row.join(",")).join("\n") + "\n",
    "evidence.json": JSON.stringify({ ...meta, rows }, null, 2) + "\n",
  };
}
