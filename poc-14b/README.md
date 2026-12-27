# POC-14B · Entity mutation and purity profiles

Can reviewers separate direct entity state changes from other effects without losing those effects? This experiment compares two CLI policies using the same .NET 11.0.101 tool, analyzer, source and project.

## Result

The [24 annotated cases](Cases.cs) produced 25 findings in each run. A single line can produce several diagnostics. See the [recorded comparison](results/evidence.json).

| CLI policy | FC012 errors | FC012M state changes to review | FC012U other warnings | Overall |
| --- | ---: | ---: | ---: | --- |
| [Strict](strict.yaml) | 23 | 0 | 2 | block |
| [Pragmatic](pragmatic.yaml) | 19 | 4 | 2 | block |

The four changes were an auto-property assignment, an increment, a compound assignment and the assignment in `Total = DateTime.UtcNow.Day`. The clock read in that last expression still blocked the check. The harness compares file, line, column and multiplicity and checks the unchanged diagnostics.

On a separate project containing only a direct self-write, Strict blocked (exit 1) and Pragmatic requested review (exit 3). Both are nonzero. With `unresolved: block` both blocked. Native compilation still emitted FC012 as an error. The CLI preserves the raw compiler receipt and reports the native exit under `purity.nativeBuildExit` in JSON and `runs[0].properties.purity.nativeBuildExit` in SARIF. Clean construction passed. Compilation errors and seven malformed policies failed the check (exit 2).

## Policy decision

Keep Strict as the default. An application may opt into review by appending this section to the [CORE05 manifest](../poc-core05/README.md). Keep the top-level `profile: fcis-core`.

```yaml
purity:
  profile: pragmatic
  entities: [Shop.Order]
```

The list matches exact, case-sensitive type names including their namespace. This experiment supports top-level, non-generic classes with simple ASCII names. An unrecognized type name has no effect. Empty lists, duplicates, wildcards and extra policy keys are rejected. Explicit Strict takes only `profile: strict`.

Roslyn attaches the owning type to a direct write to an instance field or a non-virtual auto-property declared on that class in an ordinary instance method. The CLI maps only matching FC012 entries to FC012M. A reviewer must still check whether the instance has escaped, whether other code shares it, and whether the transition preserves invariants. Ownership of the storage alone cannot answer those questions.

Writes through an argument, alias, captured instance, array, ref parameter, static field or nested reference remain blocked in the fixture. Custom setters, base members and virtual dispatch receive no exception. Generator handling and construction retain the rules from [POC-14A](https://github.com/codehardth/CH-Architecture/pull/30). This policy cannot turn a forbidden write into a pass or make a failing native build succeed.

## Reproduce

From the repository root with Git, Python 3.12 and .NET SDK 11.0.101 run `python3 poc-14b/compare.py`. The harness packs both packages, installs them in a temporary consumer and compares actual results with the snapshot. Use `--record` only when deliberately updating evidence.

## Replay on a private repository

The [first domain trial](https://github.com/codehardth/CH-Architecture/pull/30) reported 737 self-mutations among 956 findings. The original project was unavailable for this experiment. The four reclassifications above measure fixture behavior only. The real review count and false-positive rate remain unknown.

1. Use a clean copy of a trusted application pinned to one commit with the matching CLI and analyzer installed. Record the commit, SDK and package version locally. Keep the same generator list and unresolved setting for both runs.
2. Start with the default Strict manifest and run `ch-arch check --format json > strict.json`.
3. Add the Pragmatic section with your exact entity names. Run `ch-arch check --format json > pragmatic.json`. Exit 1 and 3 are completed decisions. Investigate exit 2 before comparing.
4. Run `python3 /path/to/CH-Architecture/poc-14b/totals.py strict.json pragmatic.json`. This local script checks project, generator summaries and diagnostic locations, then prints counts and statuses only. Keep raw reports private. Confirm the source revision independently.
5. Review the reclassified writes and sample unchanged FC012 errors against domain invariants before estimating precision or recall.

The CORE05 transport size limit and Central Package Management / .NET 10 SDK limitations remain open under POC-14C and POC-14D.
