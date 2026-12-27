import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import ts from "typescript";

function statement(kind, file) {
  const source = JSON.stringify(file);
  switch (kind) {
    case "type":
    case "alias-type":
      return (
        "import type { Money } from " + source + "; export type Price = Money;"
      );
    case "type-query":
      return "export type Price = import(" + source + ").Money;";
    case "export-type":
      return "export type { Money } from " + source + ";";
    case "namespace":
      return "import * as api from " + source + "; export const x = api.value;";
    case "default":
      return "import num from " + source + "; export const x = num;";
    case "renamed":
      return "import { value as v } from " + source + "; export const x = v;";
    case "unused":
      return "import { value } from " + source + "; export const x = 1;";
    case "side":
      return "import " + source + ";";
    case "dynamic":
    case "dynamic-alias":
      return "export const load = () => import(" + source + ");";
    case "export-star":
      return "export * from " + source + ";";
    case "export-named":
      return "export { value } from " + source + ";";
    case "tsx":
      return (
        "import { Price } from " + source + "; export const view = <Price />;"
      );
    case "value":
    case "index":
    case "nested":
    case "alias":
      return "import { value } from " + source + "; export const x = value;";
    default:
      throw Error("Unknown form " + kind);
  }
}

export function fixture(cases, config, layers) {
  const files = new Map([["tsconfig.json", config]]);
  const probes = [];
  for (const [id, from, to, kind, expected] of cases) {
    assert.match(id, /^[a-z-]+$/);
    assert(layers.includes(from) && layers.includes(to));
    assert(["pass", "block"].includes(expected));
    const prefix = "src/" + from + (kind === "nested" ? "/domain/order/" : "/");
    const source = prefix + id + (kind === "tsx" ? ".tsx" : ".ts");
    const base = "src/" + to + "/target/" + id;
    const target = base + (kind === "index" ? "/index.ts" : ".ts");
    const relative = path.posix.relative(path.posix.dirname(source), base);
    const file = kind.includes("alias")
      ? "@app/" + base.slice(4)
      : relative.startsWith("../")
        ? relative
        : "./" + relative;
    files.set(source, statement(kind, file) + "\n");
    files.set(
      target,
      "export const value = 1; export default value; export type Money = number; export function Price() { return null; }\n",
    );
    probes.push({ id, from, to, source, target, expected });
  }
  assert.equal(new Set(probes.map((p) => p.id)).size, cases.length);
  assert.equal(files.size, cases.length * 2 + 1);
  for (const [name, body] of files) {
    fs.mkdirSync(path.dirname(name), { recursive: true });
    fs.writeFileSync(name, body);
  }
  const fingerprint = () =>
    createHash("sha256")
      .update(
        JSON.stringify(
          [...files.keys()].sort().map((p) => [p, fs.readFileSync(p, "utf8")]),
        ),
      )
      .digest("hex");

  const parsed = ts.parseJsonConfigFileContent(
    JSON.parse(config),
    ts.sys,
    process.cwd(),
  );
  const program = ts.createProgram(parsed.fileNames, parsed.options);
  const errors = [...parsed.errors, ...ts.getPreEmitDiagnostics(program)];
  if (errors.length)
    throw Error(
      errors
        .map((e) => ts.flattenDiagnosticMessageText(e.messageText, " "))
        .join("\n"),
    );
  assert.equal(parsed.fileNames.length, probes.length * 2);
  return { probes, fingerprint };
}
