import assert from "node:assert/strict";
import { createRequire } from "node:module";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { test } from "node:test";
import { unscanned } from "./scope.mjs";

const ts = createRequire(new URL("../poc-08/package.json", import.meta.url))(
  "typescript",
);
const EXPORT = "Export not analyzed";
const LOAD = "Module-level code not analyzed";
const cases = [
  ["const DAY = 24 * 60 * 60;"],
  ["export const RATES = { vat: 7, fees: [1, -2] } as const;"],
  ["export enum Kind { A = 1, B }"],
  ["export interface Line { qty: number }"],
  ["type T = number; export type { T };"],
  ["class Local { n = 1; get() { return this.n; } }"],
  ["function unused() { return Date.now(); }"],
  ["export const now = () => Date.now();", EXPORT],
  ["const now = () => Date.now(); export { now };", EXPORT],
  ["const now = () => Date.now(); export const later = now;", EXPORT],
  ["export const api = { now: () => Date.now() };", EXPORT],
  ["export default { now() { return Date.now(); } };", EXPORT],
  ["export class Clock { now() { return Date.now(); } }", EXPORT],
  ["export let counter = 0;", EXPORT],
  ['export * from "./other";', EXPORT],
  ["const at = Date.now();", LOAD],
  ["console.log(1);", LOAD],
  ["class Local { static at = Date.now(); }", LOAD],
  ["const { PI } = Math;", LOAD],
];

test("only code that was analyzed or does nothing stays silent", (t) => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "scope-"));
  t.after(() => fs.rmSync(dir, { recursive: true }));
  fs.writeFileSync(path.join(dir, "other.ts"), "export const z = 1;");
  for (const [i, [code, expected]] of cases.entries()) {
    const file = path.join(dir, `case${i}.ts`);
    fs.writeFileSync(file, "export function price() { return 1; }\n" + code);
    const program = ts.createProgram([file], {
      target: ts.ScriptTarget.ES2022,
      module: ts.ModuleKind.ESNext,
      moduleResolution: ts.ModuleResolutionKind.Bundler,
      types: [],
    });
    assert.deepEqual(
      unscanned(program, file).map((f) => f.reason),
      expected ? [expected] : [],
      code,
    );
  }
});
