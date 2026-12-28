import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import ts from "typescript";
import { ESLint } from "eslint";
import functional from "eslint-plugin-functional";
import hooks from "eslint-plugin-react-hooks";
import parser from "@typescript-eslint/parser";
import { createHash } from "node:crypto";

export function build(cases, config) {
  fs.mkdirSync(".work", { recursive: true });
  const dir = fs.mkdtempSync(path.resolve(".work/run-"));
  const files = new Map([
    ["tsconfig.json", config],
    [
      "jsx.d.ts",
      "declare namespace JSX { interface IntrinsicElements {span:{children?:unknown};button:{children?:unknown;onClick?:()=>void}} }\n",
    ],
  ]);
  const probes = [];
  for (const [id, [group, truth, source, helper]] of Object.entries(cases)) {
    assert.match(id, /^[a-z0-9-]+$/);
    assert(["pure", "effect", "opaque"].includes(truth));
    const entry = id + "/entry." + (group === "react" ? "tsx" : "ts");
    files.set(entry, source + "\n");
    if (helper) files.set(id + "/helper.ts", helper + "\n");
    probes.push({ id, group, truth, entry });
  }
  for (const [file, source] of files) {
    const dest = path.join(dir, file);
    fs.mkdirSync(path.dirname(dest), { recursive: true });
    fs.writeFileSync(dest, source);
  }
  const fingerprint = () =>
    createHash("sha256")
      .update(
        JSON.stringify(
          [...files.keys()]
            .sort()
            .map((f) => [f, fs.readFileSync(path.join(dir, f), "utf8")]),
        ),
      )
      .digest("hex");
  const options = ts.parseJsonConfigFileContent(
    JSON.parse(config),
    ts.sys,
    dir,
  );
  const program = ts.createProgram(options.fileNames, options.options);
  const errors = [...options.errors, ...ts.getPreEmitDiagnostics(program)];
  if (errors.length)
    throw Error(
      ts.formatDiagnostics(errors, {
        getCanonicalFileName: (n) => n,
        getCurrentDirectory: () => dir,
        getNewLine: () => "\n",
      }),
    );
  assert.equal(options.fileNames.length, files.size - 1);
  const sources = [...files.keys()].filter(
    (x) => /\.tsx?$/.test(x) && !x.endsWith(".d.ts"),
  );
  return { dir, program, sources, probes, fingerprint };
}

export async function lint({ dir, program, sources }) {
  const linter = new ESLint({
    cwd: dir,
    overrideConfigFile: true,
    overrideConfig: [
      {
        files: ["**/*.{ts,tsx}"],
        languageOptions: {
          parser,
          parserOptions: { programs: [program], tsconfigRootDir: dir },
        },
        plugins: { functional, "react-hooks": hooks },
        rules: {
          "functional/immutable-data": "error",
          "functional/no-expression-statements": "error",
          "react-hooks/purity": "error",
        },
      },
    ],
  });
  const output = await linter.lintFiles(sources);
  assert.equal(output.length, sources.length);
  const issues = {};
  for (const row of output) {
    const file = path.relative(dir, row.filePath);
    issues[file] = row.messages.map((m) => {
      assert(
        !m.fatal &&
          [
            "functional/immutable-data",
            "functional/no-expression-statements",
            "react-hooks/purity",
          ].includes(m.ruleId),
        m.message,
      );
      return {
        file,
        rule: m.ruleId,
        line: m.line,
        column: m.column,
        message: m.message.split("\n")[0],
      };
    });
  }
  return issues;
}
