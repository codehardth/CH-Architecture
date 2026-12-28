// Type-check a trusted fixture before executing render on the serialized records.
import { createRequire } from "node:module";
import { readFileSync } from "node:fs";
import { pathToFileURL } from "node:url";
const ts = createRequire(new URL("../../fcis/poc-08/package.json", import.meta.url))(
  "typescript",
);
const file = process.argv[2];
const program = ts.createProgram([file], {
  strict: true,
  noEmit: true,
  target: ts.ScriptTarget.ES2022,
  module: ts.ModuleKind.ESNext,
  skipLibCheck: true,
  types: [],
});
const errors = ts.getPreEmitDiagnostics(program);
if (errors.length)
  throw Error(ts.flattenDiagnosticMessageText(errors[0].messageText, " "));
const source = program.getSourceFile(file);
const checker = program.getTypeChecker();
const exports = checker.getExportsOfModule(checker.getSymbolAtLocation(source));
const quote = exports.find((x) => x.name === "Quote");
const fn = exports.find((x) => x.name === "render").valueDeclaration;
const members = checker.getDeclaredTypeOfSymbol(quote).getProperties();
function describe(name) {
  const symbol = members.find((m) => m.name === name);
  if (!symbol) return null;
  const decl = symbol.declarations[0];
  const type = checker.getTypeOfSymbolAtLocation(symbol, decl);
  return {
    type: checker.typeToString(type),
    annotation: decl.type?.getText() ?? null,
    optional: !!(symbol.flags & ts.SymbolFlags.Optional),
    line: source.getLineAndCharacterOfPosition(decl.getStart()).line + 1,
  };
}
const exits = fn.body.statements.filter(ts.isReturnStatement);
const obj = exits.length === 1 ? exits[0].expression : null;
const review =
  obj &&
  ts.isObjectLiteralExpression(obj) &&
  obj.properties.every(ts.isPropertyAssignment)
    ? obj.properties.find((x) => x.name.getText() === "review")?.initializer
    : null;
const parameter = fn.parameters[0].name;
const declared =
  parameter &&
  fn.parameters.length === 1 &&
  checker.getTypeAtLocation(parameter).getSymbol() === quote;
const direct =
  review &&
  ts.isPropertyAccessExpression(review) &&
  review.name.text === "requiresReview" &&
  ts.isIdentifier(review.expression) &&
  checker.getSymbolAtLocation(review.expression) ===
    checker.getSymbolAtLocation(parameter);
const ownership = direct
  ? "forwarded"
  : review &&
      (ts.isBinaryExpression(review) || ts.isConditionalExpression(review))
    ? "computed"
    : "unknown";
const { render } = await import(pathToFileURL(file));
const rows = JSON.parse(readFileSync(0, "utf8"));
const rendered = rows.map((r) => render(Object.freeze(r)));
// Send a deliberately inverted domain flag without changing the amount.
// A view that recalculates the threshold will ignore this input.
const inverted = rows.map(
  (r) =>
    render(Object.freeze({ ...r, requiresReview: !r.requiresReview })).review,
);
console.log(
  JSON.stringify({
    amount: describe("amountCents"),
    flag: describe("requiresReview"),
    ownership,
    declared,
    inverted,
    rendered,
  }),
);
