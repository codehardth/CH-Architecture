import { createRequire } from "node:module";
import fs from "node:fs";
import path from "node:path";
import { validate, analyze } from "../poc-08/checker.mjs";
import { unscanned } from "./scope.mjs";

const ts = createRequire(new URL("../poc-08/package.json", import.meta.url))("typescript");
const [file] = process.argv.slice(2);
const policy = JSON.parse(fs.readFileSync(0, "utf8"));
validate(policy);
const program = ts.createProgram([file], {
  strict: true,
  noEmit: true,
  skipLibCheck: true,
  target: ts.ScriptTarget.ES2022,
  module: ts.ModuleKind.ESNext,
  moduleResolution: ts.ModuleResolutionKind.Bundler,
  types: [],
});
const errors = ts.getPreEmitDiagnostics(program);
if (errors.length) throw Error(ts.flattenDiagnosticMessageText(errors[0].messageText, " "));
const row = analyze({dir: path.dirname(file),program},path.basename(file),policy);
row.findings.push(...unscanned(program, file));
if (row.status === "pass" && row.findings.length) row.status = "review";
console.log(JSON.stringify(row));
process.exitCode = {pass:0,block:1,review:3}[row.status];
