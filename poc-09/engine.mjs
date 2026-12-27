import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { spawnSync } from "node:child_process";
import { parse } from "yaml";
import SwaggerParser from "@apidevtools/swagger-parser";
import ajv from "ajv";
import openapiTS, { astToString } from "openapi-typescript";
import ts from "typescript";

export function read(file) {
  return fs.readFileSync(file, "utf8");
}
export const yaml = (file) => parse(read(file), { maxAliasCount: 0 });
const validator = new ajv({
  strict: true,
  allErrors: true,
  addUsedSchema: false,
});

export function edit(base, change) {
  const next = structuredClone(base);
  const address = (k) => {
    const keys = k.split(".");
    const prop = keys.pop();
    assert(
      ![...keys, prop].some((p) =>
        ["__proto__", "prototype", "constructor"].includes(p),
      ),
    );
    return [
      keys.reduce((node, p) => {
        assert(Object.hasOwn(node, p), k);
        return node[p];
      }, next),
      prop,
    ];
  };
  const remove = (k) => {
    const [p, key] = address(k);
    assert(Object.hasOwn(p, key), k);
    const v = p[key];
    delete p[key];
    return v;
  };
  const set = (k, v) => {
    const [p, key] = address(k);
    p[key] = v;
  };
  for (const key of change.delete ?? []) remove(key);
  for (const [key, value] of Object.entries(change.set ?? {})) set(key, value);
  if (change.move) set(change.move[1], remove(change.move[0]));
  return next;
}

function localRefs(value) {
  if (!value || typeof value !== "object") return;
  if (Object.hasOwn(value, "$ref") && !value.$ref.startsWith("#/"))
    throw Error("external reference");
  for (const child of Object.values(value)) localRefs(child);
}
export async function validate(doc) {
  if (doc.openapi !== "3.0.3") throw Error("unsupported OpenAPI version");
  localRefs(doc);
  const ids = new Set();
  for (const item of Object.values(doc.paths ?? {})) {
    for (const op of Object.values(item)) {
      if (!op?.operationId) continue;
      if (ids.has(op.operationId))
        throw Error("duplicate operationId " + op.operationId);
      ids.add(op.operationId);
    }
  }
  return await SwaggerParser.validate(structuredClone(doc), {
    resolve: { external: false },
    dereference: { circular: false },
  });
}

export function diff(oldPath, newPath) {
  const result = spawnSync(
    "node_modules/.bin/oasdiff",
    [
      "breaking",
      "--allow-external-refs=false",
      "--format",
      "json",
      "--fail-on",
      "ERR",
      oldPath,
      newPath,
    ],
    { encoding: "utf8", timeout: 30000 },
  );
  if (result.error || ![0, 1].includes(result.status))
    throw result.error ?? Error(result.stderr);
  const findings = JSON.parse(result.stdout);
  assert(Array.isArray(findings));
  const issues = findings.map(({ id, level, text, operation, path }) => {
    assert(
      [2, 3].includes(level) && id && text,
      "Unexpected oasdiff diagnostic",
    );
    return { id, level: level === 3 ? "ERR" : "WARN", text, operation, path };
  });
  assert.equal(result.status, issues.some((m) => m.level === "ERR") ? 1 : 0);
  return issues.sort((a, b) =>
    JSON.stringify(a).localeCompare(JSON.stringify(b), "en"),
  );
}

// Probe request direction and response direction separately. Never use a v1
// response as if the new provider had promised to keep emitting it.
export function wire(v1, next, config, sample) {
  const hits = [];
  const req = (doc) =>
    doc.paths["/orders"]?.post?.requestBody?.content?.["application/json"]
      ?.schema;
  const res = (doc) =>
    doc.paths["/orders"]?.post?.responses?.["201"]?.content?.[
      "application/json"
    ]?.schema;
  function check(schema, value, step, index) {
    if (!schema) {
      hits.push({ step, index, error: "JSON body unavailable" });
      return false;
    }
    const test = validator.compile(schema);
    if (test(value)) return true;
    hits.push({ step, index, error: validator.errorsText(test.errors) });
    return false;
  }
  config.requests.forEach((data, i) => {
    assert(
      check(req(v1), data, "baseline-request", i),
      "Invalid baseline request",
    );
    check(req(next), data, "candidate-rejects-request", i);
  });
  for (const data of config.responses)
    assert(
      check(res(v1), data, "baseline-response", 0),
      "Invalid baseline response",
    );
  if (sample !== undefined && check(res(next), sample, "provider-drift", 0)) {
    check(res(v1), sample, "old-client-rejects-response", 0);
  }
  return hits;
}

export async function prepare(work, name, doc, consumer) {
  const dir = path.join(work, name);
  fs.mkdirSync(dir);
  const candidate = path.join(dir, "candidate.json");
  fs.writeFileSync(candidate, JSON.stringify(doc, null, 2) + "\n");
  const types = await openapiTS(structuredClone(doc), { silent: true });
  fs.writeFileSync(path.join(dir, "provider.d.ts"), astToString(types));
  fs.writeFileSync(path.join(dir, "consumer.ts"), consumer);
  return candidate;
}

export function compile(work, names) {
  const files = names.map((n) => path.join(work, n, "consumer.ts"));
  const options = {
    strict: true,
    noEmit: true,
    types: [],
    target: ts.ScriptTarget.ES2022,
    module: ts.ModuleKind.ESNext,
    moduleResolution: ts.ModuleResolutionKind.Bundler,
  };
  const p = ts.createProgram(files, options);
  const out = Object.fromEntries(names.map((n) => [n, []]));
  for (const e of ts.getPreEmitDiagnostics(p)) {
    const i = files.indexOf(e.file?.fileName);
    if (i === -1 || [2307, 2792, 6053].includes(e.code))
      throw Error(
        "Invalid generated project: " +
          ts.flattenDiagnosticMessageText(e.messageText, " "),
      );
    const loc = e.file.getLineAndCharacterOfPosition(e.start);
    out[names[i]].push({
      code: "TS" + e.code,
      line: loc.line + 1,
      column: loc.character + 1,
      text: ts.flattenDiagnosticMessageText(e.messageText, " "),
    });
  }
  return out;
}

export const verdict = (row, policy) =>
  row.failure
    ? "check-failed"
    : row.compiler.length ||
        row.wire.length ||
        row.diff.some((d) => policy[d.level] === "block")
      ? "block"
      : row.diff.length || row.watch.length
        ? "review"
        : "pass";
