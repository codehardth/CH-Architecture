# POC-14B · Entity mutation and purity profiles

Can reviewers separate direct entity state changes from other effects without losing those effects? This experiment compares two CLI policies using the same .NET 11.0.101 tool, analyzer, source and project.

## Result

The [24 annotated cases](Cases.cs) produced 25 findings in each run. A single line can produce several diagnostics. See the [recorded comparison](results/evidence.json).

| CLI policy | FC012 errors | FC012M state changes to review | FC012U other warnings | Overall |
| --- | ---: | ---: | ---: | --- |
| [Strict](strict.yaml) | 23 | 0 | 2 | block |
| [Pragmatic](pragmatic.yaml), as measured | 19 | 4 | 2 | block |
| Pragmatic since DEV-18C | 18 | 5 | 2 | block |

The recorded comparison holds the current row, which adds the inherited field described under [Policy decision](#policy-decision). The first four changes were an auto-property assignment, an increment, a compound assignment and the assignment in `Total = DateTime.UtcNow.Day`. The clock read in that last expression still blocked the check. The harness compares file, line, column and multiplicity and checks the unchanged diagnostics.

On a separate project containing only a direct self-write, Strict blocked (exit 1) and Pragmatic requested review (exit 3). Both are nonzero. With `unresolved: block` both blocked. The scan always compiles with the original severities, so FC012 remains an error in its evidence. The CLI reports that exit under `purity.scanBuildExit` in JSON and `runs[0].properties.purity.scanBuildExit` in SARIF. Clean construction passed. Compilation errors and seven malformed policies failed the check (exit 2).

## Policy decision

Keep Strict as the default. An application may opt into review by appending this section to the [CORE05 manifest](../../core/poc-core05/README.md). Keep the top-level `profile: fcis-core`.

```yaml
purity:
  profile: pragmatic
  entities: [Shop.Order]
```

The list matches exact, case-sensitive type names including their namespace. This experiment supports top-level, non-generic classes with simple ASCII names. A name that matches no eligible class has no effect and gives SPEC007 at its line in the manifest. That warning alone results in review, or in block with `unresolved: block`. Empty lists, duplicates, wildcards and extra policy keys are rejected. Explicit Strict takes only `profile: strict`.

Roslyn attaches the owning type to a direct write to an instance field or a non-virtual auto-property declared on that class in an ordinary instance method. The CLI maps only matching FC012 entries to FC012M. A reviewer must still check whether the instance has escaped, whether other code shares it, and whether the transition preserves invariants. Ownership of the storage alone cannot answer those questions.

Writes through an argument, alias, captured instance, array, ref parameter, static field or nested reference remain blocked in the fixture. Custom setters and virtual dispatch receive no exception. Base members did not either when this was measured. DEV-18C later applied the [POC-14F](../poc-14f/README.md) rule, so the replay now expects `FC012M` for the inherited field in `base` and still `FC012` under Strict. Generator handling and construction retain the rules from [POC-14A](https://github.com/codehardth/CH-Architecture/pull/30). This policy cannot turn a forbidden write into a pass.

## Ordinary builds

With 956 errors in the first real domain layer, a team could install the analyzer but no longer compile. Under Pragmatic an ordinary `dotnet build` therefore reports every purity finding as information, also with `TreatWarningsAsErrors`. **`ch-arch check` becomes the only gate**, so run it in CI. A clock read in Core no longer stops a local build.

| Manifest | `dotnet build` with a forbidden operation | `ch-arch check` |
| --- | --- | --- |
| Default or Strict | fails | block |
| Pragmatic | succeeds | block |

The package looks for the nearest `architecture.yaml` in the project directory or above it and reads only the profile name. The scan ignores that setting. A project that forces the informational severity into the scan fails with AR006.

## Reproduce

From the repository root with Git, Python 3.12 and .NET SDKs 11.0.101 and 10.0.1xx run `python3 research/fcis/poc-14b/compare.py`. The harness packs both packages, installs them in a temporary consumer and compares actual results with the snapshot. Use `--record` only when deliberately updating evidence, or `--feed path/to/packages` to compare packages built elsewhere.

## Replay on a private repository

The four reclassifications above measure the checked-in fixture only. Evaluate a project's own entity list locally before making a policy decision. Keep raw findings and project-specific measurements private.

1. Use a clean copy of a trusted application pinned to one commit with the matching CLI and analyzer installed. Record the commit, SDK and package version locally. Keep the same generator list and unresolved setting for both runs.
2. Start with the default Strict manifest and run `ch-arch check --format json > strict.json`.
3. Add the Pragmatic section with your exact entity names. Run `ch-arch check --format json > pragmatic.json`. Exit 1 and 3 are completed decisions. Investigate exit 2 before comparing.
4. Run `python3 /path/to/CH-Architecture/research/fcis/poc-14b/totals.py strict.json pragmatic.json`. This local script checks project, generator summaries and diagnostic locations, then prints counts and statuses only. Keep raw reports private. Confirm the source revision independently.
5. Review the reclassified writes and sample unchanged FC012 errors against domain invariants before estimating precision or recall.

[POC-14C](../poc-14c/README.md) covers reports that exceed the transport limit. The local comparison script rejects summarized reports. [POC-14D](../poc-14d/README.md) covers central package management and the .NET 10 SDK.
