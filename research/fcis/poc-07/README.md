# POC-07 · Comparative frontend architecture testing

[Results](results/outcomes.md) · [Decisions](results/decisions.csv) · [Evidence](results/evidence.json) · [Generated plans](results/plans.json)

**สรุป** ทดลองกฎเดียวบน TypeScript และ TSX ชุดเดียวกัน 32 กรณี เปลี่ยนเฉพาะสิทธิ์การ import ในรอบที่สอง พบว่าเมื่อเปิดตัวเลือกเพื่ออ่าน dependency ระดับซอร์ส เครื่องมือ 3 ตัวตรวจพบข้อห้ามทั้ง 20 กรณี ส่วน ts-arch พบ 14 กรณี ทั้งสี่ตัวไม่มี false positive ใน 12 กรณีที่อนุญาต ผลนี้วัดการ import ข้ามชั้นเท่านั้น

## Reproduce

Use Linux, Node 24 (tested with 24.24.0) and npm 11.21.3. No .NET SDK or application server is required.

```bash
cd research/fcis/poc-07
npm ci --ignore-scripts
npm test
```

Use `npm run report` to regenerate the four evidence files. The generated project remains under `.work/run-*/`. The harness never executes the generated application. It checks the fixtures with TypeScript, then calls the actual libraries through their public APIs. A broken tool, wrong layer, unmatched diagnostic, invalid steady-state control, failed policy flip or changed recorded output fails verification.

## One specification and four adapters

[architecture.yaml](architecture.yaml) allows same-layer references, Infra → Core, UI → Core and UI → Infra. All other direct references between these layers are prohibited, including type-only imports. [cases.yaml](cases.yaml) records independent expected decisions. [fixture.mjs](fixture.mjs) generates 32 importer files and 32 distinct target files. Cases cover plain imports, aliases, type references, TSX, nested folders, index resolution, side effects, literal lazy imports and re-exports.

[engines.mjs](engines.mjs) compiles the policy into three forbidden layer pairs. Each adapter runs its own resolver and emits native findings. No secondary scanner fills in missed edges. Every importer has one intended edge. The harness matches source and target paths, or source and the denied layer pair for ESLint.

| Library | Policy translation | Configuration considerations |
|---|---|---|
| [ArchUnitTS](https://github.com/LukasNiessen/ArchUnitTS) · archunit 2.6.0 | Path regex pairs and a fluent check per pair | Enable `extendedDependencies` for re-exports, import types in expressions and lazy imports |
| [ts-arch](https://github.com/ts-arch/ts-arch) · tsarch 5.4.1 | Path regex pairs and a fluent check per pair | The lockfile resolves TypeScript 3.9.10 for this library. Its graph missed six prohibited edges |
| [dependency-cruiser](https://github.com/sverweij/dependency-cruiser) · 18.9.1 | One JSON ruleset with forbidden edges | Enable validation and `tsPreCompilationDeps`, and supply tsconfig for aliases |
| [ESLint Boundaries](https://www.jsboundaries.dev/) · 7.4.5 | One policy per pair plus layer descriptors | Needs an ESLint configuration, TypeScript parser and resolver, and file classification |

The report shows generated JSON sizes as one reproducible measure of configuration volume. The small fluent plans rely on adapter code. Size alone does not measure maintenance effort.

## Why configuration matters

On the initial policy, ArchUnitTS with extended dependencies, dependency-cruiser at source level and ESLint Boundaries detected all 20 forbidden imports. ts-arch missed six. Turning off extended dependencies for ArchUnitTS produced the same six misses. Scanning transpiled code with dependency-cruiser missed five, including erased type imports. All configurations passed all 12 allowed controls.

The second run removes UI → Infra permission. Every library caught the direct import change. ts-arch still allowed the re-export and lazy variants. The runner verifies that the source and tsconfig fingerprint stays identical across both policies and all adapters. Only the normal policy contributes to TP, FN, TN and FP. Detection and miss rates divide by the 20 forbidden edges, false alarm rate by the 12 allowed ones.

For CH-Architecture, dependency-cruiser is a suitable first CI adapter because the rule format maps directly to YAML and the tool exposes a module graph. ESLint Boundaries fits editor feedback. ArchUnitTS is an alternative for teams that want architecture rules in unit tests. These are integration preferences. Three configured tools tied on this small suite.

## Dependency and scope notes

The lockfile pins direct and transitive dependencies. A scoped npm override selects minimatch 11.0.28 for ArchUnitTS to avoid the moderate advisories reported for 10.2.6. This is outside the upstream declared range. The adapter uses public RegExp path selectors. The upstream string-glob path calls an API absent from minimatch 11, so do not reuse this override for glob-based tests. A separate clean installation without the override resolved 10.2.6 and reproduced the same four evidence files with the regex adapter.

Results concern direct, locally resolvable imports on these fixtures. They do not measure transitive reachability, runtime-computed specifiers, arbitrary framework transforms, package exports, cyclic graphs, frontend purity or API contract compatibility. A passing comparison means we reproduced the recorded behavior, including misses. POC-08 is the separate purity experiment.
