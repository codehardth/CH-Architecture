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
    export declare function open():import("amqplib").Channel;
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
    // Interfaces vanish at run time, so an abstract class often serves as the port.
    (ts.isMethodDeclaration(decl) &&
      ts.getCombinedModifierFlags(decl) & ts.ModifierFlags.Abstract) ||
    ts.isMethodSignature(decl) ||
    ts.isFunctionTypeNode(decl) ||
    ts.isCallSignatureDeclaration(decl) ||
    ts.isConstructSignatureDeclaration(decl)
  );
}

function vendorType(type) {
  const decl = (type.aliasSymbol ?? type.getSymbol())?.declarations?.[0];
  return decl && vendor(decl.getSourceFile().fileName);
}

// An adapter can expose a broker object without any local SDK import.
function leaked(symbol, node) {
  if (symbol && symbol.flags & ts.SymbolFlags.Alias)
    symbol = checker.getAliasedSymbol(symbol);
  if (
    !symbol?.declarations?.some((d) => layers.has(d.getSourceFile().fileName))
  )
    return;
  return vendorType(
    symbol.flags & ts.SymbolFlags.Type
      ? checker.getDeclaredTypeOfSymbol(symbol)
      : checker.getTypeOfSymbolAtLocation(symbol, node),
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
  function leak(symbol, node) {
    const name = leaked(symbol, node);
    if (name) sdk(name, node, false);
  }
  // A library may run a callback that it receives. Inspected source shows its own calls.
  function callbacks(node, decl) {
    if (!decl || decl.getSourceFile() === source) return;
    const receiver = ts.isPropertyAccessExpression(node.expression)
      ? [node.expression.expression]
      : [];
    for (const value of [...receiver, ...(node.arguments ?? [])]) {
      const [signature] = checker.getTypeAtLocation(value).getCallSignatures();
      if (signature?.declaration && unresolved(node, signature.declaration))
        add("MQ001U", "Unresolved callback " + value.getText(), value);
    }
  }
  function visit(node) {
    if (ts.isImportDeclaration(node) || ts.isExportDeclaration(node)) {
      if (node.moduleSpecifier) moduleUse(node.moduleSpecifier);
      // export * names nothing, so look at everything that it passes on.
      if (
        ts.isExportDeclaration(node) &&
        node.moduleSpecifier &&
        !(node.exportClause && ts.isNamedExports(node.exportClause))
      ) {
        const target = checker.getSymbolAtLocation(node.moduleSpecifier);
        const name = checker
          .getExportsOfModule(target)
          .map((s) => leaked(s, node))
          .find(Boolean);
        if (name) sdk(name, node, false);
      }
    } else if (
      ts.isImportEqualsDeclaration(node) &&
      ts.isExternalModuleReference(node.moduleReference)
    ) {
      moduleUse(node.moduleReference.expression);
    } else if (ts.isImportSpecifier(node)) {
      leak(checker.getSymbolAtLocation(node.name), node.name);
    } else if (ts.isExportSpecifier(node)) {
      if (node.parent.parent.moduleSpecifier)
        leak(checker.getSymbolAtLocation(node.name), node.name);
    } else if (ts.isImportTypeNode(node)) {
      moduleUse(node.argument.literal);
      if (node.qualifier)
        leak(checker.getSymbolAtLocation(node.qualifier), node.qualifier);
    } else if (ts.isBindingElement(node)) {
      const key = node.propertyName ?? node.name;
      if (ts.isObjectBindingPattern(node.parent) && ts.isIdentifier(key))
        leak(checker.getTypeAtLocation(node.parent).getProperty(key.text), key);
    } else if (
      ts.isElementAccessExpression(node) &&
      ts.isStringLiteralLike(node.argumentExpression)
    ) {
      leak(
        checker
          .getTypeAtLocation(node.expression)
          .getProperty(node.argumentExpression.text),
        node,
      );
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
        else if (decl && layers.has(decl.getSourceFile().fileName)) {
          const result = vendorType(checker.getTypeAtLocation(node));
          if (result) sdk(result, node, false);
        } else if (probe.layer === "Core") {
          if (unresolved(node, decl))
            add("MQ001U", "Unresolved dispatch " + expr.getText(), node);
          else callbacks(node, decl);
        }
      }
    } else if (ts.isPropertyAccessExpression(node)) {
      const symbol = checker.getSymbolAtLocation(node.name);
      leak(symbol, node);
      const decl = symbol?.valueDeclaration;
      const name =
        node.parent.expression !== node &&
        decl &&
        vendor(decl.getSourceFile().fileName);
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
