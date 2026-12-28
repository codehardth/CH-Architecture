import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";
import fs from "node:fs";
import path from "node:path";
import assert from "node:assert/strict";

// Reuse the exact TypeScript and declaration versions locked by POC-08.
const require08 = createRequire(
  new URL("../../fcis/poc-08/package.json", import.meta.url),
);
const ts = require08("typescript");
const modules = fileURLToPath(
  new URL("../../fcis/poc-08/node_modules", import.meta.url),
);
const [input, output] = process.argv.slice(2);
const { policy, cases } = JSON.parse(fs.readFileSync(input, "utf8"));
const dir = fs.mkdtempSync(path.join(path.dirname(input), "ts-"));
const files = [];
for (const [id, probe] of Object.entries(cases)) {
  assert.match(id, /^[a-z][a-z0-9-]*$/);
  const file = path.join(dir, id, "probe.ts");
  fs.mkdirSync(path.dirname(file));
  fs.writeFileSync(file, probe.source);
  fs.writeFileSync(
    path.join(dir, id, "Infrastructure.ts"),
    "export function read():number {return 1;}",
  );
  files.push(file);
}
const options = {
  noEmit: true,
  strict: true,
  skipLibCheck: true,
  types: ["node"],
  typeRoots: [path.join(modules, "@types")],
  module: ts.ModuleKind.ESNext,
  target: ts.ScriptTarget.ES2022,
  moduleResolution: ts.ModuleResolutionKind.Bundler,
  paths: {
    pg: [path.join(modules, "@types/pg/index.d.ts")],
    "*": [path.join(modules, "*")],
  },
};
const compilation = ts.createProgram(files, options);
const errors = ts.getPreEmitDiagnostics(compilation);
if (errors.length)
  throw Error(
    ts.formatDiagnostics(errors, {
      getCanonicalFileName: (n) => n,
      getCurrentDirectory: () => dir,
      getNewLine: () => "\n",
    }),
  );
const checker = compilation.getTypeChecker();
const providers = new Map();
for (const [name, p] of Object.entries(policy.providers)) {
  for (const pkg of p.packages) providers.set(pkg, name);
}
function vendor(file) {
  const suffix = file.split("/node_modules/").at(-1);
  for (const [pkg, name] of providers)
    if (suffix.startsWith(pkg + "/")) return name;
}
const findings = {};
for (const file of files) {
  const id = path.basename(path.dirname(file));
  const probe = cases[id];
  const layer = policy.layers[probe.layer];
  const source = compilation.getSourceFile(file);
  const hits = [];
  function record(rule, reason, node) {
    const pos = source.getLineAndCharacterOfPosition(node.getStart());
    hits.push({
      rule,
      reason,
      file: "probe.ts",
      line: pos.line + 1,
      column: pos.character + 1,
      text: node.getText(),
    });
  }
  function visit(node) {
    const spec =
      ts.isImportDeclaration(node) || ts.isExportDeclaration(node)
        ? node.moduleSpecifier
        : ts.isImportTypeNode(node)
          ? node.argument.literal
          : ts.isCallExpression(node) &&
              node.expression.kind === ts.SyntaxKind.ImportKeyword
            ? node.arguments[0]
            : null;
    if (spec && ts.isStringLiteral(spec)) {
      const target = ts.resolveModuleName(
        spec.text,
        file,
        options,
        ts.sys,
      ).resolvedModule;
      assert(target, "Unresolved import " + spec.text);
      const name = vendor(target.resolvedFileName);
      if (name && !layer.drivers)
        record("DB002", name + " module " + spec.text, spec);
      const local = path.basename(target.resolvedFileName, ".ts");
      if (
        Object.hasOwn(policy.layers, local) &&
        local !== probe.layer &&
        !layer.dependsOn.includes(local)
      )
        record("DB002", "Forbidden layer " + local, spec);
    }
    if (ts.isCallExpression(node) || ts.isNewExpression(node)) {
      const decl = checker.getResolvedSignature(node)?.declaration;
      const name = decl && vendor(decl.getSourceFile().fileName);
      if (name) {
        if (!layer.drivers)
          record(
            "DB001",
            name + " operation " + node.expression.getText(),
            node,
          );
      } else if (
        probe.layer === "Core" &&
        policy.reviewCoreDispatch &&
        (!decl ||
          ts.isMethodSignature(decl) ||
          ts.isFunctionTypeNode(decl) ||
          ts.isCallSignatureDeclaration(decl))
      ) {
        record(
          "DB001U",
          "Unresolved dispatch " + node.expression.getText(),
          node,
        );
      }
    }
    ts.forEachChild(node, visit);
  }
  visit(source);
  findings[id] = hits;
}
fs.writeFileSync(output, JSON.stringify(findings));
