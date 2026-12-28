import assert from "node:assert/strict";
import path from "node:path";
import { projectFiles } from "archunit";
import { filesOfProject } from "tsarch";
import { cruise } from "dependency-cruiser";
import { ESLint } from "eslint";
import parser from "@typescript-eslint/parser";
import boundaries from "eslint-plugin-boundaries";

export function compile(policy) {
  assert.deepEqual(Object.keys(policy).sort(), ["layers", "version"]);
  assert.equal(policy.version, 1);
  const layers = Object.keys(policy.layers);
  assert(layers.length > 1);
  const deny = [];
  for (const from of layers) {
    assert.match(from, /^[a-z]+$/);
    const allow = policy.layers[from];
    assert(
      Array.isArray(allow) &&
        allow.every((x) => x !== from && layers.includes(x)),
    );
    assert.equal(allow.length, new Set(allow).size);
    for (const to of layers)
      if (from !== to && !allow.includes(to)) deny.push({ from, to });
  }
  return {
    archunit: deny.map(({ from, to }) => ({
      from: "^src/" + from + "/",
      to: "^src/" + to + "/",
    })),
    tsarch: deny.map(({ from, to }) => ({
      from: "^src/" + from + "/",
      to: "^src/" + to + "/",
    })),
    cruiser: {
      validate: true,
      outputType: "json",
      tsPreCompilationDeps: true,
      tsConfig: { fileName: "tsconfig.json" },
      ruleSet: {
        forbidden: deny.map(({ from, to }) => ({
          name: from + "-to-" + to,
          severity: "error",
          from: { path: "^src/" + from + "/" },
          to: { path: "^src/" + to + "/" },
        })),
      },
    },
    boundaries: {
      settings: {
        "boundaries/elements": layers.map((type) => ({
          type,
          pattern: "src/" + type,
        })),
        "import/resolver": { typescript: { project: "tsconfig.json" } },
      },
      rules: {
        "boundaries/no-unknown-files": "error",
        "boundaries/dependencies": [
          "error",
          {
            default: "allow",
            policies: deny.map(({ from, to }) => ({
              from: { element: { type: from } },
              disallow: { to: { element: { type: to } } },
              message: from + "-to-" + to,
            })),
          },
        ],
      },
    },
  };
}

// Only the tool's own violation objects determine blocks. No fallback import scanner.
async function architecture(rules, extended) {
  const hits = [];
  for (const { from, to } of rules) {
    const builder =
      extended === undefined
        ? filesOfProject()
            .matchingPattern(from)
            .shouldNot()
            .dependOnFiles()
            .matchingPattern(to)
        : projectFiles()
            .inPath(new RegExp(from))
            .shouldNot()
            .dependOnFiles()
            .inPath(new RegExp(to));
    const findings =
      extended === undefined
        ? await builder.check()
        : await builder.check({ extendedDependencies: extended });
    for (const f of findings) {
      assert(
        f.dependency,
        "Missing dependency or empty matcher: " + JSON.stringify(f),
      );
      hits.push({
        source: f.dependency.sourceLabel,
        target: f.dependency.targetLabel,
      });
    }
  }
  return hits;
}

async function cruiser(config, pre) {
  const result = await cruise(["src"], {
    ...structuredClone(config),
    tsPreCompilationDeps: pre,
  });
  const report = JSON.parse(result.output);
  assert(report.modules.length > 0 && Array.isArray(report.summary.violations));
  assert.equal(
    report.modules.filter((m) => m.source.startsWith("src/")).length,
    64,
  );
  return report.summary.violations.map((x) => ({
    source: x.from,
    target: x.to,
  }));
}

async function lint(config) {
  const eslint = new ESLint({
    overrideConfigFile: true,
    overrideConfig: [
      {
        files: ["src/**/*.{ts,tsx}"],
        plugins: { boundaries },
        languageOptions: { parser },
        ...structuredClone(config),
      },
    ],
  });
  const results = await eslint.lintFiles(["src"]);
  assert.equal(results.length, 64);
  return results.flatMap((r) =>
    r.messages.map((m) => {
      assert.equal(m.ruleId, "boundaries/dependencies", m.message);
      return {
        source: path.relative(process.cwd(), r.filePath),
        rule: m.message,
        line: m.line,
      };
    }),
  );
}

export const engines = {
  ArchUnitTS: (p) => architecture(p.archunit, true),
  "ts-arch": (p) => architecture(p.tsarch),
  "dependency-cruiser": (p) => cruiser(p.cruiser, true),
  "eslint-plugin-boundaries": (p) => lint(p.boundaries),
  "ArchUnitTS-default": (p) => architecture(p.archunit, false),
  "cruiser-transpiled": (p) => cruiser(p.cruiser, false),
};
