# POC-14O · Real-world solution architecture validation

[Project capture](solution.py) · [Roslyn graph](Graph.cs) · [Comparison](report.py) · [Aggregate evidence](results/coverage.json) · [14H protocol](../poc-14h/README.md)

## Measure a trusted checkout

Run only on trusted input in an isolated workspace. Restore and build execute project targets and source generators. Keep the checkout, archives, layer map, logs, manifest and named call traces outside Git. The layer map is a JSON object keyed by each C# project filename stem. Provide a reviewed layer label for every project. Without a map the local summary uses project names.

After [building the probe](../poc-14k/README.md#run-all-six-experiments), run from this directory with an absolute path to a new private output directory. The solution directory needs its own matching SDK selection. The private run used .NET 10.0.116 in Release with NuGet audit enabled.

```sh
python3 solution.py "$SOLUTION" "$PRIVATE" --layers "$LAYERS"
dotnet ../poc-14k/bin/Release/net10.0/Probe.dll "$PRIVATE/manifest.json" > "$PRIVATE/observed.json" 2> "$PRIVATE/binding.log"
python3 report.py "$PRIVATE/manifest.json" "$PRIVATE/observed.json" \
    --archive "$SOURCE_ZIP" --evidence "$REFERENCE_ZIP" > "$PRIVATE/totals.json"
```

A complete measurement exits 0 from the probe. Exit 2 with a report means incomplete coverage. Inspect that report before running the summary. A failure without JSON supplies no measurements. Omit both archive options for an unlabeled local run. The verifier compares the original archive checksum with the 14H evidence, checks the extracted source and project files, and requires the original C# inputs to appear in the capture.

Keep the exact manifest and source files available until the summary finishes. The private probe report records `manifestSha256` and the ordered `sourceHashes` of the files Roslyn read. The summary checks both before aggregating. Regenerate older probe reports that lack these fields. The aggregate contains no file hashes. A supplied layer map must cover every project with a nonempty label. Only omitting `--layers` enables project names as local labels.

## Definitions

- MSBuild evaluates each solution member and the active Release items. The capture records the solution restore result, per-project assets errors and individual builds in dependency order. It excludes project references marked `ReferenceOutputAssembly=false` from code dependencies.
- A project with no captured files or a code reference outside the inventory makes coverage incomplete. The layer summary counts missing references separately from references with no observed use.
- Roslyn reconstructs each compilation from source, SDK-generated files, emitted generator outputs and resolved external binaries. It links project compilations in memory. Build-time constants control conditional compilation, including generated code that depends on target framework symbols. The synthetic fixture fails compilation if those symbols are missing. A failed project can provide partial observations from evaluated files and runtime metadata. Report its build and binding status separately.
- Direct use and direct calls count project pairs, respectively by explicit type symbol and invocation target. A pair may appear in both. Indirect calls reach another solution assembly outside the caller's direct references. Cross calls count physical invocations. An unobserved reference may support generated code, configuration or dynamic dispatch.
- A path is one shortest observed suffix to a supported clock, ID or I/O operation from a cross-project call. The bounded search follows statically bound methods for up to 24 additional call edges. Paths are potential reachability, with no assertion that the call ran or violated a layer policy.
- Each call and effect carries a `traversable` flag reflecting eligibility for the same path search. The inventory retains sites excluded from traversal, including virtual, abstract and override targets and calls inside lambdas or local functions. Older reports lack this field.
- The syntax baseline counts clock and ID clues by file, line, kind and multiplicity. The archived Domain subset also checks the exact column for ten known FC012 findings. An unmatched clue needs investigation. A null missed count means no independent violation labels were available for that layer.

The scope is a single target per C# project in a traditional solution. Conditional references, build-time rewrites, implicit operations, reflection, DI dispatch, generated code and parser differences can affect coverage. The graph is a research reconstruction. The original Release builds remain the authority on compilation success.

## Private replay

The following figures and the checked-in aggregate record the run at `b28fe14`. They predate the manifest and source checks, the missing-reference count and the updates for `nameof` and `Guid.CreateVersion7(timestamp)`. The [Phase 4 comparison](#phase-4-comparison) repeats the measurement with these changes.

All 2,188 original C# files in the checksum-matched archive appeared in the evaluated inputs. MSBuild evaluated 17 projects. Sixteen restored and built individually. All sixteen compiled in Roslyn without binding errors. Eight invocation expressions in tests still lacked a bound invocation. AppHost restore returned NU1904 and NU1902. The solution therefore remains incomplete. An AppHost project dependency with ReferenceOutputAssembly disabled is excluded from the 22 code references.

| Layer | Built / evaluated | Direct references | Direct pairs with type use | Direct pairs with calls | Cross-project calls | Paths to effects | Original clock or ID clues matched | Missed / labeled |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| AppHost | 0 / 1 | 0 | 0 | 0 | 0 | 0 | 0 | Untested |
| Domain | 1 / 1 | 0 | 0 | 0 | 0 | 0 | 10 | 0 / 10 |
| Application | 1 / 1 | 2 | 2 | 1 | 262 | 5 | 123 | Unlabeled |
| Infrastructure | 1 / 1 | 2 | 2 | 1 | 485 | 3 | 20 | Unlabeled |
| Web | 1 / 1 | 2 | 1 | 2 | 1,823 | 130 | 122 | Unlabeled |
| Adapters | 5 / 5 | 4 | 4 | 4 | 27 | 1 | 4 | Unlabeled |
| Tests | 7 / 7 | 12 | 12 | 11 | 20,245 | 2,097 | 1,632 | Unlabeled |

The [aggregate evidence](results/coverage.json) separates binding errors from build and restore outcomes. All 1,911 original syntax clues matched by file, line, kind and multiplicity. The web compilation contained another 122 clock or ID sites in generated sources. Clues include legitimate shell and test code. Only the ten archived Domain findings have an exact labeled comparison. The 2,236 potential effect paths include 2,097 starting in test projects. Cross-project counts include generated code, indirect dependencies and repeated call sites. The unbound count includes invocation syntax that does not yield a Roslyn IInvocationOperation after excluding nameof. No recall or purity claim applies to the full solution.

## Phase 4 comparison

[Phase 3 totals](results/coverage.json) at `b28fe14` · [Phase 4 totals](results/phase4.json) at `36032d5` · [Separate Billing controls](../poc-14g/README.md)

A fresh capture used the same solution, layer map, .NET 10.0.116 SDK, Release configuration and enabled NuGet audit. The two capture manifests matched. The new run also passed the archive, manifest and per-file hash checks. All shared fields matched in all seven layers.

| Measurement | Phase 3 | Phase 4 |
|---|---:|---:|
| Original C# inputs | 2,188 | 2,188 |
| Evaluated / built / rebound projects | 17 / 16 / 16 | 17 / 16 / 16 |
| Direct references / type use / calls | 22 / 21 / 19 | 22 / 21 / 19 |
| References outside the inventory | Unmeasured | 0 |
| Cross-project invocations | 22,842 | 22,842 |
| Potential effect paths from tests / other projects | 2,097 / 139 | 2,097 / 139 |
| Matched original clock or ID clues | 1,911 / 1,911 | 1,911 / 1,911 |
| Missed / labeled Domain sites | 0 / 10 | 0 / 10 |
| Unbound invocation expressions in tests / AppHost | 8 / 123 | 8 / 123 |

The private comparison also counted complete invocation and path records with multiplicity, including locations and ordered path steps. There were zero additions and zero removals across 22,842 cross-project calls, 2,236 potential paths and 2,298 observed effect records. Named traces remain private.

Both runs have partial coverage. AppHost still failed restore with NU1902 and NU1904. Its fallback compilation reported 14 binding errors. The other 16 projects had zero binding errors. The probe exited 2 as expected for this incomplete solution. This comparison cannot establish recall outside the ten labeled sites or validate the synthetic Billing assumptions on private business logic.

## Phase 6 rerun against Phase 5

The [strategic design study](../../ddd/poc-ddd03/results/observations.md) ran a separate zero-configuration source survey. The 14O control retained the prior private input archive, layer map, Release settings, enabled NuGet audit and .NET SDK 10.0.116. A fresh solution capture and probe passed the archive and source evidence checks. The manifest, full observations and seven-layer summary matched Phase 5 byte for byte.

| Measurement | Phase 5 | Phase 6 |
|---|---:|---:|
| Original C# inputs | 2,188 | 2,188 |
| Evaluated / built / rebound projects | 17 / 16 / 16 | 17 / 16 / 16 |
| Cross-project calls | 22,842 | 22,842 |
| Effect records | 2,298 | 2,298 |
| Potential effect paths | 2,236 | 2,236 |
| Matched original clock or ID clues | 1,911 / 1,911 | 1,911 / 1,911 |
| Missed / labeled Domain sites | 0 / 10 | 0 / 10 |

Multiset comparisons found zero additions and removals in each of the three call, effect and path inventories. Both runs are partial. AppHost restore failed with NU1902 and NU1904 and its fallback produced 14 binding errors and 123 unbound invocations. Tests had another eight unbound invocations. The probe returned 2. Unchanged observations do not imply complete coverage or validate business boundaries.

## Phase 7 rerun against Phase 6

The fresh Release capture on SDK 10.0.116 kept audit enabled and used the same private archive, source-evidence checks and seven-layer mapping. Manifest, full observations and aggregate results matched Phase 6 byte for byte. Multiset comparison of complete records found no additions or removals across 22,842 cross-project calls, 2,298 effect records and 2,236 potential paths. The 2,188 original inputs yielded 1,911 matched clock or ID clues and zero misses at ten labeled Domain sites.

Coverage remains partial. All 17 projects were evaluated, 16 built and rebound, and AppHost failed restore with NU1902 and NU1904. There were 14 fallback binding errors, 123 unbound AppHost invocations and eight unbound test invocations. The probe exited 2. Graph replay preserved 7,604 nodes and 25,229 edges, checking all 1,238 path starts. [GRAPH06](../../graph/poc-graph06/README.md) measures this partial report separately from dense controls. [DDD03A](../../ddd/poc-ddd03a/results/observations.md) uses a restricted subset of build metadata for a separate survey.
