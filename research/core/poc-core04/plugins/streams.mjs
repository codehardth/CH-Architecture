import { readFileSync, realpathSync } from "node:fs";
import { createRequire } from "node:module";
import { relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { compile, check } from "../../../fcis/poc-11/contract.mjs";

const root = realpathSync(fileURLToPath(new URL("../../../../", import.meta.url)));
const { parse } = createRequire(new URL("../../../fcis/poc-11/package.json", import.meta.url))("yaml");
function read(path) {
  const full = realpathSync(resolve(root, path));
  if (relative(root, full) !== path || path.startsWith("../")) throw Error("noncanonical input");
  return readFileSync(full);
}

const { inputs, ...request } = JSON.parse(readFileSync(0, "utf8"));
const { protocol, operation, plugin, slot } = request;
if (protocol !== "ch.analyzer/1" || plugin !== "ch.streams" || !["sse", "ws"].includes(slot))
  process.exit(2);

const capabilities = ["asyncapi", slot];
if (operation === "describe") {
  console.log(JSON.stringify({ ...request, capabilities }));
} else if (operation === "check") {
  let evidence;
  try {
    const model = await compile(parse(read(inputs.contract).toString("utf8")));
    evidence = check(model, {
      transport: slot, address: inputs.address, action: inputs.action,
      chunks: [read(inputs.capture)],
    });
  } catch {
    evidence = { status: "check-failed", reason: "invalid-input" };
  }
  const status = evidence.status;
  const covered = status === "check-failed" ? [] : capabilities;
  console.log(JSON.stringify({ ...request, status, covered, evidence }));
  process.exitCode = { pass: 0, block: 1, "check-failed": 2, review: 3 }[status];
} else process.exitCode = 2;
