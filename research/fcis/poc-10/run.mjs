import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import assert from "node:assert/strict";
import ts from "typescript";
import { parse } from "yaml";
import { probe } from "./transport.mjs";

const read = (f) => fs.readFileSync(f, "utf8");
const put = (f, s) => fs.writeFileSync(f, s);
const hash = (s) => createHash("sha256").update(s).digest("hex");
const config = parse(read("architecture.yaml"));
const clients = ["connect", "web"];
const bufBin = path.resolve("node_modules/.bin/buf");
function buf(cwd, ...args) {
  const r = spawnSync(bufBin, args, { cwd, timeout: 30000, encoding: "utf8" });
  if (r.error || r.signal) throw r.error ?? Error(r.signal);
  return r;
}
function must(r) {
  if (r.status !== 0) throw Error(r.stderr + r.stdout);
  return r.stdout;
}
function breaking(cwd, base, category) {
  const r = buf(
    cwd,
    "breaking",
    ".",
    "--against",
    base,
    "--config",
    JSON.stringify({ version: "v2", breaking: { use: [category] } }),
    "--error-format=json",
  );
  if (r.status === 0) return [];
  if (r.status !== 100 || !r.stdout.trim())
    throw Error(r.stderr || "Incomplete diff");
  return r.stdout
    .trim()
    .split("\n")
    .map((s) => {
      const { type, message } = JSON.parse(s);
      assert(type && message);
      return { type, message };
    });
}
function compile(dir) {
  const files = clients.map((c) => path.resolve(dir, c + ".ts"));
  const p = ts.createProgram(files, {
    noEmit: true,
    strict: true,
    moduleResolution: ts.ModuleResolutionKind.Bundler,
    module: ts.ModuleKind.ESNext,
    target: ts.ScriptTarget.ES2022,
    types: [],
    skipLibCheck: true,
  });
  const result = { connect: [], web: [] };
  for (const d of ts.getPreEmitDiagnostics(p)) {
    const i = files.indexOf(d.file?.fileName);
    const text = ts.flattenDiagnosticMessageText(d.messageText, " ");
    if (i < 0 || [2307, 7016].includes(d.code)) throw Error(text);
    result[clients[i]].push({
      code: "TS" + d.code,
      line: d.file.getLineAndCharacterOfPosition(d.start).line + 1,
      text,
    });
  }
  return result;
}

async function evaluate(work, id, source) {
  const cwd = path.join(work, id);
  fs.mkdirSync(cwd);
  put(path.join(cwd, "orders.proto"), source);
  const sha256 = hash(source);
  const build = buf(
    cwd,
    "build",
    ".",
    "--error-format=json",
    "-o",
    path.join(work, id + ".binpb"),
  );
  if (build.status !== 0) {
    const messages = (build.stdout + build.stderr)
      .trim()
      .split("\n")
      .map((s) => JSON.parse(s));
    assert(
      messages.length &&
        messages.every((m) => m.path === "orders.proto" && m.message),
    );
    return {
      sha256,
      verdict: "check-failed",
      validation: messages.map((m) => m.message),
    };
  }
  const out = path.join(work, id + "-client");
  must(buf(".", "generate", cwd, "-o", out));
  for (const c of clients)
    fs.copyFileSync(c + ".ts", path.join(out, c + ".ts"));
  const diffs = {};
  for (const mode of ["WIRE", "WIRE_JSON", "FILE"])
    diffs[mode] = breaking(cwd, path.join(work, "unchanged"), mode);
  const diagnostics = compile(out);
  const { Orders, file_orders } = await import(
    path.join(out, "es/orders_pb.js")
  );
  const stub = read(path.join(out, "web/OrdersServiceClientPb.ts"));
  // Every service in the file is published, not only the one the readers use.
  const methods = file_orders.services
    .flatMap((s) => s.methods)
    .map((m) => ({
      name: m.parent.name + "." + m.name,
      kind: m.methodKind,
      webStub: stub.includes("'/" + m.parent.typeName + "/" + m.name + "'"),
    }));
  const unsupported = methods
    .filter((m) =>
      config.requiredClients.some((client) =>
        client === "grpcWebText"
          ? !m.webStub
          : !["unary", "server_streaming"].includes(m.kind),
      ),
    )
    .map((m) => m.name);
  const block =
    Orders.typeName !== config.service ||
    diffs[config.block].length ||
    diffs.FILE.some((d) => config.blockRules.includes(d.type)) ||
    clients.some((c) => diagnostics[c].length) ||
    unsupported.length;
  const verdict = block
    ? "block"
    : diffs[config.review].length
      ? "review"
      : "pass";
  return {
    sha256,
    service: Orders.typeName,
    diffs,
    diagnostics,
    methods,
    unsupported,
    verdict,
  };
}

async function bench() {
  assert.equal(config.version, 1);
  assert(
    config.requiredClients.length &&
      config.requiredClients.every((c) =>
        ["connectGrpcWeb", "grpcWebText"].includes(c),
      ),
  );
  assert(
    ["WIRE", "WIRE_JSON", "FILE"].includes(config.block) &&
      config.review === "FILE",
  );
  assert.equal(typeof config.service, "string");
  assert(
    Array.isArray(config.blockRules) &&
      config.blockRules.every((r) => /^[A-Z_]+$/.test(r)),
  );
  const cases = parse(read("cases.yaml"));
  const base = read("orders.proto");
  fs.mkdirSync(".work", { recursive: true });
  const work = fs.mkdtempSync(path.resolve(".work/run-"));
  const results = {};
  const mismatch = [];
  assert.equal(Object.keys(cases)[0], "unchanged");
  for (const [id, [before, after, expected]] of Object.entries(cases)) {
    assert.match(id, /^[a-z-]+$/);
    if (id !== "unchanged") assert.equal(base.split(before).length, 2, id);
    const result = await evaluate(work, id, base.replace(before, after));
    if (result.verdict !== expected)
      mismatch.push([id, expected, result.verdict]);
    results[id] = result;
    console.log(id, result.verdict);
  }
  assert.equal(Object.keys(results).length, 29);
  const transport = await probe(work);
  assert.deepEqual(mismatch, []);
  const evidence = {
    buf: must(buf(".", "--version")).trim(),
    consumers: clients.map((c) => hash(read(c + ".ts"))),
    transport,
    results,
  };
  const rows = Object.entries(results).map(([name, x]) => [
    name,
    ...["WIRE", "WIRE_JSON", "FILE"].map((k) =>
      x.diffs ? x.diffs[k].length : "—",
    ),
    ...clients.map((c) => (x.diagnostics ? x.diagnostics[c].length : "—")),
    x.unsupported?.join(", ") || "—",
    x.verdict,
  ]);
  const report = [
    "# POC-10 · Browser RPC compatibility",
    "",
    "[Protocol](../README.md) · [Evidence](evidence.json) · [Cases](../cases.yaml)",
    "",
    "Each Buf column counts findings. Client columns count TypeScript diagnostics. Missing capabilities are checked even on newly added RPCs. Invalid proposals stop before generation.",
    "",
    "| Change | WIRE | WIRE_JSON | FILE | Connect | gRPC-Web | Unsupported RPCs | Verdict |",
    "|---|---:|---:|---:|---:|---:|---|---|",
    ...rows.map((row) => "| " + row.join(" | ") + " |"),
    "",
    "## Transport probes",
    "",
    "| RPC | Connect protocol | gRPC-Web protocol via Connect-ES | gRPC-Web text stub |",
    "|---|---|---|---|",
    ...transport.map((row) => "| " + row.join(" | ") + " |"),
    "",
  ].join("\n");
  for (const [file, value] of Object.entries({
    "results/evidence.json": JSON.stringify(evidence, null, 2) + "\n",
    "results/outcomes.md": report,
  })) {
    if (process.argv[2] === "--check") assert.equal(read(file), value, file);
    else if (process.argv[2] === "--write") put(file, value);
    else throw Error("Use --check or --write");
  }
  fs.rmSync(work, { recursive: true });
}
await bench();
