// Inspect one bounded SSE capture or one reassembled text message from stdin.
import { readFileSync } from "node:fs";
import { parse } from "yaml";
import { compile, check } from "./contract.mjs";

try {
  const [contract, transport, address, action] = process.argv.slice(2);
  const model = await compile(parse(readFileSync(contract, "utf8")));
  const verdict = check(model, {
    transport,
    address,
    action,
    chunks: [readFileSync(0)],
  });
  console.log(JSON.stringify(verdict));
  process.exitCode = { pass: 0, block: 1, "check-failed": 2, review: 3 }[
    verdict.status
  ];
} catch (error) {
  console.log(
    JSON.stringify({ status: "check-failed", reason: error.message }),
  );
  process.exitCode = 2;
}
