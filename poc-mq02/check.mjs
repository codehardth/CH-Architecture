import { readFileSync } from "node:fs";
import { parse } from "yaml";
import { rollout, exits } from "./rollout.mjs";

const files = process.argv.slice(2);
let report;
try {
  if (files.length !== 4)
    throw new Error("Expected producerV1 consumerV1 producerV2 consumerV2");
  const [producerV1, consumerV1, producerV2, consumerV2] = files.map((path) =>
    parse(readFileSync(path, "utf8")),
  );
  report = await rollout({ producerV1, consumerV1, producerV2, consumerV2 });
} catch (error) {
  report = { status: "check-failed", reason: error.message };
}
console.log(JSON.stringify(report, null, 2));
process.exitCode = exits[report.status];
