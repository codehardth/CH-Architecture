import { createRequire } from "node:module";
import path from "node:path";

const ts = createRequire(new URL("../poc-08/package.json", import.meta.url))(
  "typescript",
);

// The POC-08 checker follows one exported function. Report the runtime code it never looks at,
// so that silence about that code cannot become a pass.
export function unscanned(program, file) {
  const dir = path.dirname(file);
  const findings = [];
  const has = (node, kind) => node.modifiers?.some((m) => m.kind === kind);

  // Evaluating these at load time calls nothing and reads nothing outside the module.
  function inert(node) {
    if (!node) return true;
    if (
      ts.isParenthesizedExpression(node) ||
      ts.isAsExpression(node) ||
      ts.isSatisfiesExpression(node)
    )
      return inert(node.expression);
    if (ts.isPrefixUnaryExpression(node))
      return (
        ![ts.SyntaxKind.PlusPlusToken, ts.SyntaxKind.MinusMinusToken].includes(
          node.operator,
        ) && inert(node.operand)
      );
    if (ts.isBinaryExpression(node))
      return (
        node.operatorToken.kind < ts.SyntaxKind.FirstAssignment &&
        inert(node.left) &&
        inert(node.right)
      );
    if (ts.isArrayLiteralExpression(node)) return node.elements.every(inert);
    if (ts.isObjectLiteralExpression(node))
      return node.properties.every(
        (p) =>
          !(p.name && ts.isComputedPropertyName(p.name)) &&
          (ts.isShorthandPropertyAssignment(p) ||
            ts.isMethodDeclaration(p) ||
            ts.isAccessor(p) ||
            (ts.isPropertyAssignment(p) && inert(p.initializer))),
      );
    return (
      ts.isLiteralExpression(node) ||
      ts.isIdentifier(node) ||
      ts.isArrowFunction(node) ||
      ts.isFunctionExpression(node) ||
      [
        ts.SyntaxKind.TrueKeyword,
        ts.SyntaxKind.FalseKeyword,
        ts.SyntaxKind.NullKeyword,
      ].includes(node.kind)
    );
  }

  for (const source of program.getSourceFiles()) {
    if (source.isDeclarationFile || source.fileName.includes("/node_modules/"))
      continue;
    const isEntry = path.resolve(source.fileName) === path.resolve(file);
    const record = (node, reason) => {
      const pos = source.getLineAndCharacterOfPosition(node.getStart(source));
      findings.push({
        file: path.relative(dir, source.fileName),
        line: pos.line + 1,
        column: pos.character + 1,
        path: [],
        status: "review",
        reason,
        code: "FC012U",
        text: node.getText(source).slice(0, 200),
      });
    };
    for (const s of source.statements) {
      if (
        ts.isImportDeclaration(s) ||
        ts.isInterfaceDeclaration(s) ||
        ts.isTypeAliasDeclaration(s) ||
        ts.isEmptyStatement(s) ||
        has(s, ts.SyntaxKind.DeclareKeyword)
      )
        continue;
      // Exported functions of the entry file are the checker's job. It rejects any number but one.
      if (ts.isFunctionDeclaration(s)) continue;
      if (ts.isExportDeclaration(s)) {
        const typeOnly =
          s.isTypeOnly ||
          (s.exportClause &&
            ts.isNamedExports(s.exportClause) &&
            s.exportClause.elements.every((e) => e.isTypeOnly));
        if (isEntry && !typeOnly) record(s, "Export not analyzed");
        continue;
      }
      if (ts.isVariableStatement(s)) {
        const declarations = s.declarationList.declarations;
        const constant = s.declarationList.flags & ts.NodeFlags.Const;
        if (
          !declarations.every(
            (d) => ts.isIdentifier(d.name) && inert(d.initializer),
          )
        )
          record(s, "Module-level code not analyzed");
        else if (
          isEntry &&
          has(s, ts.SyntaxKind.ExportKeyword) &&
          !(
            constant &&
            declarations.every((d) => d.initializer && isData(d.initializer))
          )
        )
          record(s, "Export not analyzed");
        continue;
      }
      if (
        ts.isEnumDeclaration(s) &&
        s.members.every((m) => inert(m.initializer))
      )
        continue;
      if (
        ts.isClassDeclaration(s) &&
        !(isEntry && has(s, ts.SyntaxKind.ExportKeyword)) &&
        !s.heritageClauses &&
        !has(s, ts.SyntaxKind.Decorator) &&
        s.members.every(
          (m) =>
            !ts.isClassStaticBlockDeclaration(m) &&
            !has(m, ts.SyntaxKind.StaticKeyword) &&
            !(m.name && ts.isComputedPropertyName(m.name)),
        )
      )
        continue;
      record(
        s,
        has(s, ts.SyntaxKind.ExportKeyword) || ts.isExportAssignment(s)
          ? "Export not analyzed"
          : "Module-level code not analyzed",
      );
    }
  }
  return findings;

  // Exported plain values need no analysis. Exported functions, even nested in an object, do.
  function isData(node) {
    let plain = inert(node) && !ts.isIdentifier(node);
    const visit = (n) => {
      if (
        ts.isFunctionLike(n) ||
        ts.isShorthandPropertyAssignment(n) ||
        (ts.isPropertyAssignment(n) && ts.isIdentifier(n.initializer))
      )
        plain = false;
      ts.forEachChild(n, visit);
    };
    visit(node);
    return plain;
  }
}
