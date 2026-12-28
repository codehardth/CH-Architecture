import assert from "node:assert/strict";
import path from "node:path";
import ts from "typescript";

export function validate(p) {
  assert.equal(p.version, 1);
  for (const key of ["maxDepth", "maxCalls"])
    assert(Number.isSafeInteger(p.traversal[key]) && p.traversal[key] > 0);
  for (const list of [
    p.globals,
    p.mutators,
    ...Object.values(p.allow),
    ...Object.values(p.forbidden),
    ...Object.values(p.drivers).flatMap((d) => [d.packages, d.methods]),
  ]) {
    assert(
      Array.isArray(list) &&
        list.length &&
        list.every((s) => typeof s === "string" && s.length) &&
        new Set(list).size === list.length,
    );
  }
  for (const [owner, names] of Object.entries(p.allow)) {
    assert(
      !names.some((name) => p.forbidden[owner]?.includes(name)),
      "Conflicting allow and deny",
    );
  }
}

function packageOf(decl) {
  const filename = decl?.getSourceFile().fileName;
  if (!filename?.includes("/node_modules/")) return undefined;
  return filename
    .split("/node_modules/")
    .at(-1)
    .match(/^(@[^/]+\/[^/]+|[^/]+)\//)?.[1];
}
function member(expr) {
  if (ts.isPropertyAccessExpression(expr)) return expr.name.text;
  if (
    ts.isElementAccessExpression(expr) &&
    ts.isStringLiteral(expr.argumentExpression)
  )
    return expr.argumentExpression.text;
}

// Interpret direct calls with per-invocation receiver origins. No fixture names or expected labels.
export function analyze({ dir, program }, file, policy) {
  const checker = program.getTypeChecker();
  const root = program.getSourceFile(path.join(dir, file));
  const entries = root.statements.filter(
    (s) =>
      ts.isFunctionDeclaration(s) &&
      s.body &&
      s.modifiers?.some((m) => m.kind === ts.SyntaxKind.ExportKeyword),
  );
  assert.equal(entries.length, 1, "Expected one exported function in " + file);
  const findings = [],
    frames = [],
    calls = [],
    visited = [];
  let remaining = policy.traversal.maxCalls;
  function location(node) {
    const sf = node.getSourceFile();
    const pos = sf.getLineAndCharacterOfPosition(node.getStart());
    return {
      file: path.relative(dir, sf.fileName),
      line: pos.line + 1,
      column: pos.character + 1,
    };
  }
  function record(node, status, reason) {
    const trail = frames.map((f) => f.name);
    findings.push({
      ...location(node),
      path: trail,
      status,
      reason,
      code: status === "block" ? "FC012" : "FC012U",
      text: node.getText(),
    });
  }
  function write(node, origin) {
    if (origin === "fresh") return;
    const definite = origin === "input" || origin === "shared";
    record(
      node,
      definite ? "block" : "review",
      "Mutation of " + origin + " receiver",
    );
  }
  function run(fn, args, site) {
    if (
      frames.length >= policy.traversal.maxDepth ||
      --remaining < 0 ||
      frames.some((f) => f.decl === fn)
    ) {
      record(site, "review", "Recursion or traversal limit");
      return "unknown";
    }
    const name = fn.name?.getText() ?? fn.parent.name?.getText() ?? "<lambda>";
    const bindings = new Map();
    const frame = { decl: fn, name };
    frames.push(frame);
    visited.push({ ...location(fn), name });
    function bind(binding, origin) {
      if (ts.isIdentifier(binding))
        bindings.set(checker.getSymbolAtLocation(binding), origin);
      else
        for (const el of binding.elements)
          if (ts.isBindingElement(el))
            bind(el.name, origin === "fresh" ? "unknown" : origin);
    }
    for (const [i, p] of fn.parameters.entries()) {
      bind(p.name, args[i] ?? "unknown");
      if (p.initializer) record(p, "review", "Optional initializer");
    }
    function origin(node) {
      if (!node) return "unknown";
      if (ts.isIdentifier(node)) {
        const sym = checker.getSymbolAtLocation(node);
        if (bindings.has(sym)) return bindings.get(sym);
        const d = sym?.valueDeclaration;
        if (
          d &&
          ts.isVariableDeclaration(d) &&
          ts.isSourceFile(d.parent.parent.parent)
        )
          return "shared";
      }
      if (
        ts.isParenthesizedExpression(node) ||
        ts.isAsExpression(node) ||
        ts.isNonNullExpression(node)
      )
        return origin(node.expression);
      if (
        ts.isObjectLiteralExpression(node) ||
        ts.isArrayLiteralExpression(node)
      )
        return "fresh";
      if (ts.isConditionalExpression(node)) {
        const a = origin(node.whenTrue),
          b = origin(node.whenFalse);
        return a === b ? a : "unknown";
      }
      if (
        ts.isPropertyAccessExpression(node) ||
        ts.isElementAccessExpression(node)
      ) {
        const parent = origin(node.expression);
        return parent === "fresh" ? "unknown" : parent;
      }
      return results.get(node) ?? "unknown";
    }
    const results = new Map();
    function inspectCall(node) {
      const decl = checker.getResolvedSignature(node)?.declaration;
      const pkg = packageOf(decl);
      const owner = decl?.parent.name?.getText();
      const key = decl?.name?.getText() ?? member(node.expression);
      const target = node.expression;
      const receiver =
        ts.isPropertyAccessExpression(target) ||
        ts.isElementAccessExpression(target)
          ? target.expression
          : null;
      const args = node.arguments ?? [];
      const isBuiltin =
        decl &&
        (program.isSourceFileDefaultLibrary(decl.getSourceFile()) ||
          pkg === "@types/node");
      const reject = (reason) => {
        record(node, "block", reason);
        return "unknown";
      };
      const uncertain = (reason) => {
        record(node, "review", reason);
        return "unknown";
      };
      if (decl?.getSourceFile().isDeclarationFile) {
        for (const [driver, rule] of Object.entries(policy.drivers)) {
          if (rule.packages.includes(pkg) && rule.methods.includes(key))
            return reject(driver + " · " + pkg + "." + key);
        }
        if (isBuiltin) {
          if (owner === "DateConstructor" && ts.isNewExpression(node)) {
            if (!args.length) return reject("Ambient new Date()");
            if (
              args.length === 1 &&
              checker.getTypeAtLocation(args[0]).flags & ts.TypeFlags.NumberLike
            )
              return "fresh";
            return uncertain("Date construction");
          }
          if (owner === "DateConstructor" && !key && !ts.isNewExpression(node))
            return reject("Ambient Date()");
          if (policy.forbidden[owner]?.includes(key))
            return reject(owner + "." + key);
          if (!owner && policy.globals.includes(key)) return reject(key);
          if (owner === "Array" && policy.mutators.includes(key)) {
            const base = origin(receiver);
            write(node, base);
            return ["reverse", "sort", "fill"].includes(key) ? base : "unknown";
          }
          if (policy.allow[owner]?.includes(key))
            return key === "slice" ? "fresh" : "value";
        }
      }
      if (
        decl?.body &&
        !decl.getSourceFile().isDeclarationFile &&
        decl.getSourceFile().fileName.startsWith(dir + "/") &&
        (ts.isFunctionDeclaration(decl) ||
          ts.isArrowFunction(decl) ||
          ts.isFunctionExpression(decl))
      ) {
        calls.push({
          ...location(node),
          from: name,
          to: decl.name?.getText() ?? decl.parent.name?.getText() ?? "<lambda>",
        });
        return run(decl, args.map(origin), node);
      }
      return uncertain("Unresolved call · " + target.getText());
    }
    let returned = "value";
    function visit(node) {
      if (ts.isFunctionLike(node)) return;
      if (ts.isVariableDeclaration(node)) {
        if (node.initializer) visit(node.initializer);
        bind(node.name, origin(node.initializer));
        return;
      }
      if (ts.isCallExpression(node) || ts.isNewExpression(node)) {
        ts.forEachChild(node, visit);
        results.set(node, inspectCall(node));
        return;
      }
      if (ts.isPropertyAccessExpression(node)) {
        const sym = checker.getSymbolAtLocation(node.name);
        const decl = sym?.valueDeclaration;
        const owner = decl?.parent.name?.getText();
        if (
          decl &&
          program.isSourceFileDefaultLibrary(decl.getSourceFile()) &&
          policy.forbidden[owner]?.includes(node.name.text) &&
          ts.isPropertySignature(decl)
        )
          record(node, "block", owner + "." + node.name.text);
        if (decl && ts.isGetAccessorDeclaration(decl) && decl.body)
          run(decl, [], node);
      }
      const assignment =
        ts.isBinaryExpression(node) &&
        node.operatorToken.kind >= ts.SyntaxKind.FirstAssignment &&
        node.operatorToken.kind <= ts.SyntaxKind.LastAssignment;
      const increment =
        (ts.isPrefixUnaryExpression(node) ||
          ts.isPostfixUnaryExpression(node)) &&
        [ts.SyntaxKind.PlusPlusToken, ts.SyntaxKind.MinusMinusToken].includes(
          node.operator,
        );
      if (assignment || increment || ts.isDeleteExpression(node)) {
        const left = assignment
          ? node.left
          : increment
            ? node.operand
            : node.expression;
        if (
          ts.isPropertyAccessExpression(left) ||
          ts.isElementAccessExpression(left)
        )
          write(node, origin(left.expression));
        else if (ts.isIdentifier(left)) {
          const sym = checker.getSymbolAtLocation(left);
          if (!bindings.has(sym)) write(node, origin(left));
          else bindings.set(sym, "unknown");
        } else record(node, "review", "Unsupported assignment");
      }
      ts.forEachChild(node, visit);
      if (ts.isReturnStatement(node) && node.expression)
        returned = origin(node.expression);
    }
    visit(fn.body);
    if (!ts.isBlock(fn.body)) returned = origin(fn.body);
    frames.pop();
    return returned;
  }
  const entry = entries[0];
  run(
    entry,
    entry.parameters.map(() => "input"),
    entry,
  );
  const status = findings.some((f) => f.status === "block")
    ? "block"
    : findings.length
      ? "review"
      : "pass";
  return { status, findings, calls, visited };
}
