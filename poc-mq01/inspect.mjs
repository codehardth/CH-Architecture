import assert from "node:assert/strict";
import fs from "node:fs";
import { isBuiltin } from "node:module";
import path from "node:path";
import ts from "typescript";

const [input, output] = process.argv.slice(2);
const { policy, cases } = JSON.parse(fs.readFileSync(input, "utf8"));
const dir = fs.mkdtempSync(path.join(path.dirname(input), "ts-"));
const options = {
  noEmit: true,
  strict: true,
  skipLibCheck: true,
  types: ["node"],
  target: ts.ScriptTarget.ES2022,
  module: ts.ModuleKind.ESNext,
  moduleDetection: ts.ModuleDetectionKind.Force,
  moduleResolution: ts.ModuleResolutionKind.Bundler,
};
const layers = new Map();
for (const [layer, body] of Object.entries({
  Core: "export function decide(id:string) { return id; }",
  Infrastructure: `
    export declare function save(id:string):void;
    export declare const channel:import("amqplib").Channel;
  `,
})) {
  const file = path.join(dir, layer + ".ts");
  fs.writeFileSync(file, body);
  layers.set(file, layer);
}
const files = Object.keys(cases).map((id) => {
  assert.match(id, /^[a-z0-9-]+$/);
  const file = path.join(dir, id + ".ts");
  fs.writeFileSync(file, cases[id].source);
  return file;
});
const program = ts.createProgram(files, options);
const errors = ts.getPreEmitDiagnostics(program);
if (errors.length)
  throw Error(
    ts.formatDiagnostics(errors, {
      getCanonicalFileName: (n) => n,
      getCurrentDirectory: () => dir,
      getNewLine: () => "\n",
    }),
  );
const checker = program.getTypeChecker();
const providers = new Map();
for (const [name, p] of Object.entries(policy.providers)) {
  for (const pkg of p.packages) {
    const resolved = ts.resolveModuleName(
      pkg,
      files[0],
      options,
      ts.sys,
    ).resolvedModule;
    assert.equal(resolved?.packageId?.name, pkg, "Missing package " + pkg);
    providers.set(pkg, name);
  }
}

function vendor(file) {
  const suffix = file.split("/node_modules/").at(-1);
  for (const [pkg, name] of providers)
    if (suffix.startsWith(pkg + "/")) return name;
}

// Primitive library methods and an implicit local class constructor can have
// signature shapes similar to injected callbacks. Neither is a broker port.
function unresolved(node, decl) {
  if (!decl) {
    const target = checker.getTypeAtLocation(node.expression).getSymbol();
    return !(ts.isNewExpression(node) && target?.flags & ts.SymbolFlags.Class);
  }
  const origin = decl.getSourceFile();
  if (
    program.isSourceFileDefaultLibrary(origin) ||
    origin.fileName.includes("/node_modules/@types/node/")
  )
    return false;
  return (
    ts.isMethodSignature(decl) ||
    ts.isFunctionTypeNode(decl) ||
    ts.isCallSignatureDeclaration(decl) ||
    ts.isConstructSignatureDeclaration(decl)
  );
}

function inspect(file, probe) {
  const source = program.getSourceFile(file);
  const layer = policy.layers[probe.layer];
  const findings = [];
  function add(rule, reason, node) {
    const pos = source.getLineAndCharacterOfPosition(node.getStart());
    findings.push({
      rule,
      reason,
      file: path.basename(file),
      line: pos.line + 1,
      column: pos.character + 1,
      text: node.getText(),
    });
  }
  function sdk(name, node, operation) {
    if (layer.broker) return;
    const rule =
      probe.layer === "Shell" ? "MQ003" : operation ? "MQ001" : "MQ002";
    add(
      rule,
      name +
        (operation ? " operation " + node.expression.getText() : " reference"),
      node,
    );
  }
  function moduleUse(spec) {
    if (!spec || !ts.isStringLiteralLike(spec)) {
      if (probe.layer === "Core")
        add("MQ001U", "Computed module", spec ?? source);
      return;
    }
    const target = ts.resolveModuleName(
      spec.text,
      file,
      options,
      ts.sys,
    ).resolvedModule;
    if (!target && isBuiltin(spec.text)) return;
    assert(target, "Unresolved import " + spec.text);
    const name = vendor(target.resolvedFileName);
    if (name) sdk(name, spec, false);
    const other = layers.get(target.resolvedFileName);
    if (other && other !== probe.layer && !layer.dependsOn.includes(other))
      add("MQ002", "Forbidden dependency " + other, spec);
  }
  function visit(node) {
    if (ts.isImportDeclaration(node) || ts.isExportDeclaration(node)) {
      if (node.moduleSpecifier) moduleUse(node.moduleSpecifier);
    } else if (ts.isImportSpecifier(node)) {
      // An adapter can re-export a broker object without any local SDK import.
      const target = checker.getAliasedSymbol(
        checker.getSymbolAtLocation(node.name),
      );
      if (
        target.declarations?.some((d) => layers.has(d.getSourceFile().fileName))
      ) {
        const type = checker.getTypeAtLocation(node.name);
        const decl = (type.aliasSymbol ?? type.getSymbol())?.declarations?.[0];
        const name = decl && vendor(decl.getSourceFile().fileName);
        if (name) sdk(name, node.name, false);
      }
    } else if (ts.isImportTypeNode(node)) {
      moduleUse(node.argument.literal);
    } else if (ts.isCallExpression(node) || ts.isNewExpression(node)) {
      const expr = node.expression;
      const requireCall =
        ts.isIdentifier(expr) &&
        expr.text === "require" &&
        checker
          .getSymbolAtLocation(expr)
          ?.declarations?.some((d) => d.getSourceFile().isDeclarationFile);
      if (expr.kind === ts.SyntaxKind.ImportKeyword || requireCall) {
        moduleUse(node.arguments[0]);
      } else {
        const decl = checker.getResolvedSignature(node)?.declaration;
        const name = decl && vendor(decl.getSourceFile().fileName);
        if (name) sdk(name, node, true);
        else if (probe.layer === "Core" && unresolved(node, decl)) {
          add("MQ001U", "Unresolved dispatch " + expr.getText(), node);
        }
      }
    } else if (
      ts.isPropertyAccessExpression(node) &&
      node.parent.expression !== node
    ) {
      const decl = checker.getSymbolAtLocation(node.name)?.valueDeclaration;
      const name = decl && vendor(decl.getSourceFile().fileName);
      if (name) sdk(name, node, false);
    }
    ts.forEachChild(node, visit);
  }
  visit(source);
  return findings;
}

const results = {};
for (const file of files) {
  const id = path.basename(file, ".ts");
  results[id] = inspect(file, cases[id]);
}
fs.writeFileSync(output, JSON.stringify(results));
