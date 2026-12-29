# Read results and fix findings

[CLI](cli-reference.md) · [Policy](policy-reference.md) · [Baselines](baseline.md) · [Try an example in Thai](getting-started.th.md#demo) · [ภาษาไทย](diagnostics.th.md)

Start with `status` and `exit` from `check`, then read `covered` and `diagnostics`. When a report has several levels, `check-failed` takes precedence over `block`, then `review`, then `pass`. The exit number only identifies the status.

| Code or symptom | What to check |
|---|---|
| `FC012` | Review the [clock guidance](#clock-read) or inspect the API or write it points to. Pass the value in, or return a result for the Shell to act on |
| `FC012U` | For example `f()`, where the caller supplies a `Func<int>`. Find out what the callback does, and pass its result in if you can. `unresolved: block` turns findings that need review into a block |
| `FC012M` | In Pragmatic, check whether changing the entity affects other users of it or breaks its rules |
| `FC012G` | Check the name and number of findings of the [source generator](#generated-code) before accepting it |
| `CLI002` or `SPEC000` | Check the current folder, the location of the YAML file and the project path. With several projects, pass `--project` to init |
| `AR002` | Follow the reported cycle and remove the reference that leads back to the first project |
| `AR004` | Read the target project in the message. Check `ProjectReference` items and imported files, then remove the reference or review `allowProjects` with the team |
| `AR006` | For a solution, check that MSBuild can evaluate every project and that each has a single target framework. If `gate` says `Package restore failed`, check that the temporary build can reach the package feeds and their credentials, and try `dotnet restore` on the same solution. For a Core, run a Release build of the selected project, compare the package version with `ch-arch --version`, and check that nothing disables the analyzer or suppresses its findings with a pragma |
| Restore cannot find the package | Run `dotnet nuget list source` in the application root. Check that the files still exist and that a `NuGet.Config` with `<clear />` has not removed the source. If it has, add the source to the config that the application uses |
| `SPEC001` / `SPEC002` | Use a single YAML document without tags, anchors, aliases or merge keys, and remove duplicate keys |
| `SPEC003` / `SPEC004` | Check for missing or extra keys, value formats, paths and the solution's members. Write `version: 1` without quotes |
| `SPEC006` | Remove duplicate entities, generators, projects or allowed targets |
| `SPEC007` | Check the full name and case of the entity in Pragmatic. A name that matches no supported type needs review |
| `SPEC008` | A [temporary exception](policy-reference.md#time-limited-exceptions) expired. Remove it or review the reason and expiry again. Dates use UTC. |
| `CLI001` | Check option names and order with `ch-arch --help`. `baseline create` and `update` accept text and JSON. `baseline diff` also accepts `--format llm` |
| `CLI003` | Read the MSBuild message, and check file access, the target framework and version conflicts during init |
| `CLI004` | Check that the baseline exists for diff or update, use a new file name for create, and check that the policy, project and rules match those it was created with |
| `GATE001` | Check that Git works, the full history is available and both commits are given as full SHAs |
| `GATE002` | Check that both commits have a policy at the same path with the same profile. When introducing a policy, use `check` in the first pull request |
| `GATE003` | Review the policy diff, including comments and line endings. A changed rule can hide findings or report old ones as added. See [how to read a gate result](ci-cd.md#pull-request-gate) |
| `GATE004` | Inspect the protected path, deletion, rename or Git mode change. Ask the owner to review the diff before merging |
| `GATE005` | Inspect the changed C# file for suppressions, ambiguous encoding or size limits. [Guardrails](agents.md#guarded-pr-comparison) can flag a comment too |
| `DISC001` | Check the Release build, target framework and discovery evidence for the selected project |
| `DISC002` | Check that the policy targets this project, the type name matches and the candidate is selectable. Resolve marker and ownership conflicts |
| `DISC003` | Review the latest YAML and repeat the preview. Only approve the current digest if the diff is safe |
| `ADOPT001` | Check the selected policy, analyzer and initial scan. Retry with stable inputs and inspect the underlying diagnostics |
| `ADOPT002` | Check that the baseline path is new, setup is complete and the preview still matches. Review the latest preview and any failed verification scan |
| `DASH001` | The [team manifest](dashboard.md#contract) is unreadable or contradicts itself. Fix it first, because no dashboard is written |
| `DASH002` | One report is missing, damaged or from another revision. The message names the reason. Generate that report again or correct its manifest entry |

<a id="writes"></a>
## FC012 writes

`adopt` names what each write reaches. Only the first two kinds can become `FC012M`. The write must also be in an ordinary method of a top-level, non-generic class that the policy names.

| Category | The write reaches |
|---|---|
| `self-write` | A field or automatic property that the class declares, on its own instance |
| `inherited-write` | The same kind of storage in a base class of the same project, on its own instance |
| `own-member-write` | The same instance, but not proven to be plain storage: a virtual or custom setter, a partial or `ref` property, a member of a struct field, a captured constructor parameter, a base class in another project, a lambda that can run later, or `+=` or `++` with an operator or conversion from another project |
| `member-object-write` | An object that this instance refers to. It can be a child or another aggregate. A C# 14 instance operator such as `wallet += 1` also changes that object |
| `other-object-write` | A parameter, a local object or another instance |
| `static-write` | Static state, or an object reached through it |

The category describes the target and changes no verdict. Naming a base class in the policy does not cover classes that inherit from it. Under Pragmatic, some writes change after an upgrade from v0.1.0-preview.1. A baseline shows each as one resolved and one added finding:

- An `inherited-write` moves from `FC012` to `FC012M`.
- `+=` or `++` with a C# 14 instance operator, or with an operator or implicit conversion from an unanalyzed project, moves from `FC012M` to `FC012`. It could change more than the entity, so it blocks again. Operators on framework value types such as `DateTimeOffset` are not affected.

<a id="clock-read"></a>
## FC012 clock reads

`check` and `gate` can explain a direct clock read in hand-written Core code. For example, if `Order.IsDue` reads `DateTime.UtcNow`, Roslyn identifies the property and the containing member. The decision may change at the cutoff. The analyzer cannot determine whether this path runs or which boundary the business intends.

For an inclusive UTC cutoff, move the read to the caller and pass the instant as data.

```csharp
// Core
public static bool IsDue(DateTime cutoff, DateTime nowUtc) => nowUtc >= cutoff;

// Shell, inside the calling method
var due = Order.IsDue(cutoff, DateTime.UtcNow);
```

Use fixed instants one tick before, at and after the cutoff. This example should return `false`, `true`, `true`. Check whether your rule includes equality before copying it.

| Property | What to verify with the caller |
|---|---|
| `DateTime.UtcNow`, `DateTimeOffset.UtcNow` | Pass the UTC instant once per decision and preserve its type. |
| `DateTime.Now`, `DateTimeOffset.Now` | Confirm the required zone and offset. Test the same instant under different host zones. |
| `DateTime.Today` | Pass the intended business date. Test both sides of local midnight when the UTC date differs. |

Read `diagnostics[].guidance` in JSON or `runs[].results[].properties.guidance` in SARIF. When present, the guidance object contains `category`, `member`, `operation`, `evidence`, `possibleImpact`, `suggestedFix`, `example` and `suggestedTest`. The existing rule, message, location, severity and exit code still apply. The CLI, HTML, dashboard and VS Code Problems display these suggestions without editing the source. A grouped entry describes the first occurrence only.

For a nested function, `member` includes the containing member and the local function signature or `anonymous function`. Check when the function runs before deciding where to capture the time. A deferred callback may need a new instant for every invocation.

The guidance uses resolved symbols. Generated code, unresolved dispatch, `nameof` and lambdas quoted into expression trees receive no clock advice. A query provider may translate the expression without invoking the CLR getter. The original policy can still report FC012. Baseline identities and allowed exceptions are unchanged.

The dashboard and VS Code accept older reports without guidance and accept clock advice only for an FC012 error whose message names the same clock property. Incomplete or mismatched advice fails report import. If optional guidance exceeds the adapter budget or raises the JSON report above the dashboard’s 16 MiB limit, the CLI omits that guidance across formats to preserve findings. The usual [large report limits](#large-reports) still apply.

<a id="effect-guidance"></a>
## Guidance for five more operations

Use the same JSON and SARIF fields as the [clock example](#clock-read). The rule and exit code come from the existing policy. The CLI adds advice after comparing the baseline, applying exceptions and selecting PR findings.

| Category | Evidence in Core | What to try |
|---|---|---|
| `id-generation` | `Guid.NewGuid()` or either `Guid.CreateVersion7` overload | Generate the ID in Shell. Retry one command with its original ID. |
| `randomness` | A call to `System.Random.Next`, `NextInt64`, `NextSingle`, `NextDouble` or `NextBytes` | Pass the draw into Core. Check both sides of a threshold. Reading `Random.Shared` alone supplies no draw. |
| `external-mutation` | A mutating `List<T>` call traced to external storage | Return a proposed change. Check that planning it twice leaves inputs intact before Shell applies it once. Local or uncertain owners receive no mutation advice. |
| `mutable-global-state` | A mutable static field declaration or reference, or a static property declared with a setter | Pass a snapshot into Core. Alternate two rates and repeat the first calculation. |
| `unresolved-call` | An FC012U invocation with runtime dispatch, including an interface or delegate | Inspect the target and captures. If the provider performs effects, fetch the value in Shell only when needed. |

FC012U alone cannot establish an effect. The same advice applies under `unresolved: review` and `unresolved: block`. The policy can flag both `base.Price()` and `source.Price()` for a virtual method. Only the virtual call through `source` gets dispatch advice. A direct call to a concrete static interface method also has a fixed target.

Method groups, quoted lambdas, `nameof` and generated code receive no invocation advice. For example, saving `Guid.NewGuid` as a delegate and invoking `Guid.NewGuid()` can both trigger FC012. Only the invocation gets ID guidance.

Use a matching dashboard and VS Code 0.1.2 or later to import these categories. Reports without guidance remain valid. [Packaged tests](../tests/product/effect_guidance.py) exercise controls and compile the emitted examples with the same policy.

<a id="large-reports"></a>
## Reports with thousands of findings

For a Core, if the data from the child process exceeds 16 MiB, the checker tries to summarize it. It groups findings by file, code, severity and related owner type, and keeps the first location of each group. If it cannot deliver complete evidence, the result is `check-failed`.

| Data | JSON from `check` | SARIF |
|---|---|---|
| Status | `status`, `exit` | `runs[0].properties.status`, `runs[0].invocations[0].exitCode` |
| Findings | `diagnostics[]` | `runs[0].results[]` |
| Number in a group | `count` if present | `occurrenceCount` if present |
| Compiler summary | `summary.findings`, `summary.entries` | `runs[0].properties.summary` |
| Graph of a complete solution scan | `projects` | `runs[0].properties.projects` |
| Temporary exceptions | `exceptions` if the policy has any | `runs[0].properties.exceptions` |

For example, if `summary.findings` is 12,000 and `summary.entries` is 30, those 30 groups stand for 12,000 compiler findings. Read findings from other rules, such as `AR004`, and the `generated` section separately, because the CLI adds them afterwards. Never use the array length as the total. [See how the report is built](../src/product/Cli/Adapter.cs).

A baseline scan has a 64 MiB limit and needs every finding individually. So does a `check` whose policy has an exception for a Core warning. If only a summary is available, the CLI refuses to compare or write and returns exit 2. Fix the largest groups first, then try again.

## Generated code

The CLI combines findings in the output of a source generator into one `FC012G` per generator, with its name, the number of findings and a sample location. Under `unresolved: review` the result is review, unless something more severe is found. Review a generator before accepting it by assembly name in the policy.

```yaml
acceptedGenerators: [System.Text.RegularExpressions.Generator]
```

An accepted generator no longer affects the result, but its counts stay in every report format. Other generators still need review, or are blocked under `unresolved: block`.

Only output that the compiler places in the generator directory qualifies. An `<auto-generated>` header has no effect. Placing a compiled file in that directory by hand or turning `FC012G` off returns `check-failed` with `AR006`.
