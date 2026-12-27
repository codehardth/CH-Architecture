# CH-Architecture

A comparative C# Functional Core / Imperative Shell (FCIS) proof of concept. The working question is whether **FC012** can detect side effects and ambient inputs without rejecting valid local computations. These are synthetic test fixtures, not a production certification or a ranking of NuGet releases.

[Offline dashboard](results/CH-Purity-Report.html) (download and open) · [Case matrix](results/matrix.csv) · [Policy](architecture.yaml) · [Test inputs](cases.json) · [Raw diagnostics](results/diagnostics.json) · [CH analyzer](src/CH/CoreAnalyzer.cs)

## Findings

Each row has the same 72 marked C# fixtures. Count one outcome per fixture, taking the strongest diagnostic. There are 33 known effects, 27 pure computations, nine cases with unknown behavior at the boundary and three policy probes.

| Analyzer | Effect block / review / missed | Pure block / review / silent | Opaque silent | Policy flagged | Median csc time |
|---|---:|---:|---:|---:|---:|
| PurityAnalyzer (Y) | 31 / 0 / 2 | 9 / 0 / 18 | 7/9 | 2/3 | 1298 ms (+24.3%) |
| Purity.Analyzer (R) | 23 / 0 / 10 | 13 / 0 / 14 | 2/9 | 2/3 | 1142 ms (+9.4%) |
| CH.Architecture v0.1 | 28 / 5 / 0 | 3 / 8 / 16 | 1/9 | 3/3 | 1168 ms (+11.9%) |

**No tool meets the example gate.** At default severity, Y blocked the most known effects. CH trades hard stops for review. Its 19 review-only cases (26.4% of 72) include 5 known effects, 8 pure, 6 opaque. Promoting every review to a block catches all 33 known effects in this sample while increasing pure blocks from 3 to 11 of 27. A warning that nobody reviews is a potential escape. Y and R did not emit a distinct review outcome here. Silence is not evidence of purity.

- Y missed Ref and StaticClock. R missed 10 including input array writes, implicit operator effects and Generated. R intentionally opts out of generated code.
- CH blocks LocalArray, Memory and LocalSeed despite deterministic results. CH only requests review for External, SharedList, MutateList, Culture and IndirectList. Inspect alias provenance, escaping references and collection calls before expanding the allowlist.
- All three are silent on Lazy. A foreach over an injected IEnumerable can invoke arbitrary iterator code. Do not assume source purity when enumeration is deferred.
- The 4 unmarked controls repeat two effects and two pure examples without attributes. Y and R remain silent on all four as expected for opt-in analyzers. CH blocks both effects plus LocalArray. These controls are excluded from the main score.
- The 22 original probes favor CH. In the 50 added marked cases alone, effect block/review/miss is Y 20/0/1, R 15/0/6, CH 17/4/0. Pure block/review/silent is Y 8/0/16, R 11/0/13, CH 3/8/13. This is a hand-built challenge set. Do not extrapolate rates to real projects.

**Decision for the next iteration** — keep CH in advisory evaluation, benchmark Y as a second opinion on mutations, and reserve a fresh holdout from actual projects before selecting an engine. Prioritize an iterator probe and separate local allocations from input mutations. No analyzer was tuned against these scores.

## Reproduce on Linux

Requirements: Python 3.10+, PyYAML, .NET SDK 10.0.100 including net10.0 reference pack 10.0.0. The SDK is pinned for historical comparison. Use an isolated development environment. No production code or credentials are required.

```sh
python3 -m venv .venv
. .venv/bin/activate
python3 -m pip install -r requirements.txt
python3 prepare.py       # once per fresh checkout, downloads MIT upstream source
python3 run.py           # compiles analyzers, analyzes cases, benchmarks compiler
python3 score.py         # refreshes summary, matrix and standalone report
```

Use `python3 run.py --fast` followed by `python3 score.py` to skip timing (clears old timing data). Run in a disposable copy if you wish to retain the original results. `python3 score.py --gate CH` returns 1 for a quality gate failure, 0 for a pass. Other keys: Y, R. Re-run analysis before using a gate on new source. The gate scores fixtures only, not an application build. It does not verify that a checked-in result belongs to modified sources.

## Declarative specification v1

[architecture.yaml](architecture.yaml) controls diagnostic severity mapping, unresolved actions and gate thresholds. Change `unresolved_action` to `block` and re-run score.py to model treating explicit unknowns as errors. The dashboard switch upgrades all reviews for comparison. Neither changes analyzer internals. The gate requires zero silent known effects, zero hard blocks on pure cases and no silent opaque cases. Review is allowed. This is a deliberately strict pilot policy. Do not use these limits as a production acceptance rule without calibration.

## Protocol

- The same source files and metadata are submitted to csc, once without any analyzer and once with each analyzer independently. The external library is built without analyzers from Lib.cs and the upstream EnforcedPure attribute. IsPure is a local marker per upstream convention. Both attributes are on entry F (or the class in two field-only probes), not on helpers. Each case has its own namespace. CH evaluates every body. A finding inside any helper in the same file counts. This tests file-level detection, not the ability to trace an effect to its caller.
- Oracle definitions in cases.json use observable value semantics, fixed valid inputs, stable runtime, no concurrent input mutation. Local collections, in-memory buffers, seeded local randomness and fresh arrays are allowed. Ambient time, environmental or culture dependence, external I/O and mutation of inputs or shared state are effects. External and ExternalPure use known source compiled into a separate assembly. Unknown implementations, dynamic calls and lazy sequences are opaque. Network (creation only), State (declaration only) and MethodGroup (delegate creation) are policy-only. Opaque and policy are outside binary FP/FN metrics. A hard block means an error under the scoring policy, independent of the rule's stated reason.
- Full fixtures are compiled, never executed. Expected analyzer errors are captured as SARIF. The runner checks the no-analyzer baseline, compiler/driver failures and positive/negative canaries Alias and Add. Findings retain message and location. Different rule intent can explain disagreements. A blocked effect is not proof that the underlying cause was correctly identified.
- The compiler timing subset is eight clean case shapes copied into 16 unique namespaces each. Each invocation starts a fresh csc process with parallel compilation disabled, emits a DLL and includes startup and metadata load. One warm-up round, eight rotating measured rounds, no project restore. Median delta is relative to the no-analyzer median of 1044 ms. See [raw timings](results/timing.json). Timings overlap and depend on host load. They do not measure incremental builds, IDE latency or CI wall time.
- Source pins: [ymassad/PurityAnalyzer](https://github.com/ymassad/PurityAnalyzer/tree/146e07b63057378bb2d7b23dd9e1d1044ab89099) and [ralphpw/Purity.Analyzer](https://github.com/ralphpw/Purity.Analyzer/tree/8c2ba3a5433ddcdbdfa90744b040dc540c318393). Both upstream licenses are retained in locally prepared source. GitHub archive checksums in prepare.py fail closed if a tarball changes. Review source before updating checksums.
- These are ported source builds, not stock packages. Adapters replace the original project files to target net10.0 and SDK Roslyn. Y drops one unused Workspaces namespace import. Resources and R's whitelist are included. R runs in its default Standard mode. CH is the unmodified pilot. No assumption of equivalent compatibility with older SDKs, IDE hosts or upstream distributions.
