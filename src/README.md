# CH.Purity

The Functional Core purity analyzer, extracted from [POC-03](../research/fcis/poc-03/Purity/CoreAnalyzer.cs) and [POC-05](../research/fcis/poc-05/Engine/CallIndex.cs) so that it can change without disturbing recorded evidence. The POCs keep their own copies. The POC-04 gate and the POC-05 scanner do not use this project yet.

- `CoreAnalyzer` reports FC012 (block) and FC012U (review) inside one compilation.
- `CallIndex` attributes those findings to method bodies and links calls across assemblies.
- `CallGraph.Trace` returns the verdict for an entry point with the shortest path to each finding.

- `ImplicitCalls` and `Formatting` cover code the compiler writes, such as `Dispose`, `Deconstruct` and `ToString`.
- `PureApi` lists standard library members that are safe, together with the conditions on their arguments.

## What passes and what needs review

| Code | Verdict | Why |
|---|---|---|
| `lines.Sum(l => l.Qty)` | pass | The lambda is checked as part of the method |
| `lines.Sum(f)` with `f` supplied by the caller | review | Nobody knows what `f` does |
| `xs.Sum()` with `IEnumerable<int> xs` | review | Enumerating may run any iterator |
| `vendors.OrderBy(v => v.Name)` | review | String order follows the current culture. Pass `StringComparer.Ordinal` |
| `$"{count}"`, `$"{seq:D5}"` | pass | Policy choice for integers. A negative sign can still vary by culture |
| `$"{amount}"`, `$"{count:N0}"` | review | Use `string.Create(CultureInfo.InvariantCulture, ...)` |
| `a == b` on records | pass when every field compares plainly | A custom `Equals` needs review, and so does a type seen only as metadata in `Distinct` or `GroupBy` |
| `xs.Length`, `list.Count`, `map.Count` | pass | Arrays, List and Dictionary expose stored sizes |
| `set.Count` or `set.Count()` on `SortedSet<T>` | review | A live `GetViewBetween` view can invoke its comparer while refreshing its size |
| `xs.Count` with `IReadOnlyList<int> xs` | review | The caller may supply any implementation |
| `throw new ArgumentException("x")`, `ThrowIfNull(x)` | pass | The arguments alone decide whether it fails. The listed exception types only store what they receive |
| `Debug.Assert(n > 0, "positive")` | pass | Same reason. Its arguments are checked, and `Debug.WriteLine` still blocks |
| `init => rate = value` on an ordinary instance field | pass | The initialized object owns the storage |
| `init` writing through a `ref` or `readonly ref` field | block | The target may belong to the caller, even in a copy made with `with` |
| `new Order { Id = id }`, `this.Id = id` in a constructor | pass | Nobody else has the object yet. A setter body is analyzed where it is declared |
| `new Order { Open = true }` with a virtual or external setter | review | The setter may run any code |
| `new Order { Buyer = { Name = n } }` | block | `Buyer` already exists and may be shared |
| `order.Id = id` later, or `this.Id = id` in a method | block | The object may be shared by then |
| `array[0] = x` on a new array | block | Ownership is the subject of [POC-06](../research/fcis/poc-06/README.md) |

A setter written by hand, such as `set => id = value`, still blocks because its body may also run later. An auto-property has no such body.

FC012G reports the same operations as information when they appear in source generator output. The [product analyzer targets](product/Purity/CH.Architecture.Purity.targets) and [CORE05 fixture](../research/core/poc-core05/README.md#generated-code) supply the compiler generator path. See [FC012G and generator review](../docs/diagnostics.md#generated-code) for the CLI decision.

language-ext is not covered. Its types need review as code outside the analyzed source.

Before adding a member to `PureApi`, add a case to `Effects` or `Unknown` for whatever its arguments can smuggle in. An allowlist without those conditions let effects through in the first prototype.

## Test

.NET SDK 10 or later. Roslyn is taken from the SDK, so nothing is restored from NuGet.

```bash
cd src
dotnet run --project CH.Purity.Tests -c Release                # verify
dotnet run --project CH.Purity.Tests -c Release -- --explain   # show why pure cases do not pass
dotnet run --project CH.Purity.Tests -c Release -- --update    # accept new verdicts
```

The suite covers the 76 inputs of POC-01, the 33 entry points of POC-05 and the procurement [fixtures](CH.Purity.Tests/Fixtures). Fixtures are analyzed and never executed. To add a case, add a public static method to `Pure`, `Effects` or `Unknown`.

Two checks run on every case.

1. The verdict equals the one recorded in [verdicts.csv](CH.Purity.Tests/verdicts.csv). A change in behaviour shows up in review as a diff of that file.
2. Only code labelled pure may pass. Exceptions are listed in [known-gaps.txt](CH.Purity.Tests/known-gaps.txt). `--update` does not touch that list.

The cases are hand-written. They catch regressions and say nothing about detection rates on real projects.

## Adversarial purity tests

The same command also indexes [Adversarial.Core](CH.Purity.Tests/Fixtures/Adversarial.cs) separately.
Each public entry on Cases declares its exact expected verdict in its name.
Block requires an FC012 path, Review requires unresolved evidence without a block, and Pass is a control.
Neither the snapshot update nor the historical gap list can approve a mismatch.
Fixtures are compiled in memory and never executed. Successful checks cover these examples only.
