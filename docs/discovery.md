# Review entities before changing policy

[CLI](cli-reference.md) · [ภาษาไทย](discovery.th.md) · [Decision guide](ddd-guide.md) · [Packaged tests](../tests/product/discovery.py)

Run in a trusted repository root. The installed CLI builds one single-target C# project in Release. MSBuild can run arbitrary project code, restore packages and write build outputs. The discovery analyzer ships inside the tool and also runs during [adoption](adoption.md) to provide entity evidence. You can start without an analyzer reference or a policy.

```sh
ch-arch discover --project Shop.Domain/Shop.Domain.csproj
ch-arch discover --project Shop.Domain/Shop.Domain.csproj --format html > discovery.html
ch-arch discover --project Shop.Domain/Shop.Domain.csproj --format json > discovery.json
```

The offline report embeds the same `ch.architecture/discovery/1` JSON and can export it. A successful scan exits 0 even when people need to review a conflict. Invalid input, missing compiler evidence, a failed compilation or a refused proposal exits 2. Existing FC012 findings can coexist with a successful discovery. Keep using `ch-arch check` for the enforcement decision.

## Read the evidence

**A · Entity candidates.** Review concrete top-level, non-generic source classes in the selected project. Each signal contributes once. An inherited or local Id property adds 2, a recognized entity family adds 3, an instance transition adds 1, a Key or Table mapping adds 3, ownership adds 1, a Save or repository contract adds 1 and a root marker adds 3. Three points suggest an entity. ValueObject, IValueObject or ComplexType suggests a value object. Competing signals or unresolved ownership require review. Scores are heuristics. For a type with three points or more, `review` names the decision that the score leaves open, such as who owns it or whether other code shares an instance. The fixture results do not measure precision on other codebases.

**B · Aggregate roots.** The conventions are IAggregateRoot and AggregateRoot with zero or one base type parameter. To supplement them, add the following section to an existing `fcis-core` policy for this project. Use `--policy` for an alternate path. Discovery reads the default `architecture.yaml` if present.

```yaml
ddd:
  aggregateRoots:
    interfaces:
      - Shop.IRoot
      - type: Shared.IMarker
        assembly: Contracts
    baseClasses:
      - Shop.Root<>
      - 'Shared.Base<,>'
```

Roslyn compares original definitions through inherited interfaces and base classes, including referenced assemblies. Specify open generic arity and a simple assembly name when needed. A missing or ambiguous marker prevents selection until resolved. The optional settings supply evidence only. They do not grant a purity exception.

A lifecycle contract also supports a root. `Save` counts on any interface. `Add`, `AddAsync` and `SaveAsync` count only on an interface named `I…Repository`, because those names are too common elsewhere. The type must be the first parameter of a method that is not private and does not return it through `out`. The interface, or the class that implements a generic one, must be declared in the selected project. An interface such as `IOrderRepository : IRepository<Order>` also counts, because it names the type. So does a class that implements `IRepository<Order>` directly. An open `IRepository<T>` supplies no evidence by itself. A class that implements such a contract, has no Id or marker and keeps the type in a list is storage, not an owner. Its evidence shows `storage` and the list is left out of the ownership graph.

Each kind of evidence appears separately.

| Kind | Meaning |
|---|---|
| `declared`, `convention` | A configured marker or a conventional one |
| `inherits` | Each base class. An unrecognized base shows which name to configure as a marker |
| `identity` | A local or inherited Id property |
| `transition` | An instance method declared in the type itself that changes the current instance. Changes made by a base class do not count |
| `contract`, `repository` | A Save contract, or a method on an `I…Repository` interface |
| `save` | A call that passes the type to Save |
| `storage` | A repository class keeps the named type in a list |

`reasons` states what supports the root status and what was not observed. A type with a marker alone stays Candidate or Declared, and its reasons list the missing evidence. Check whether the marker was added for a technical purpose, such as a log or an attachment.

`scope.analyzed` names the project that supplied the evidence. `scope.notAnalyzed` lists its direct project references. Marker types can come from any referenced assembly, including an indirect one that is not listed. A listed path can also point to a missing project, because the build only warns about it. Classes and repositories in those projects are not read. Run discovery on each of them separately. Projects that refer to the selected one are not listed either.

**C · Ownership.** Follow each private readonly BCL List field to its element type. The list must start new and empty, and every added element must be new. The tool follows an element from its creation to one `Add` or `Insert`.

| Shape | Result |
|---|---|
| A new child added directly, or through a local that is then returned or used through its own members | Proposed child |
| A factory method that cannot be overridden, where every return supplies its own new child, optionally after guards | Proposed child |
| A private method that adds its parameter, where every call in the type passes a new child and does not keep a returned one | Proposed child |
| A list on an owner created in the same method | Proposed child with `populate` evidence |
| Reading, sorting or removing elements, and handing the list out as `IEnumerable<T>`, `IReadOnlyList<T>` or `IReadOnlyCollection<T>` | No effect on the proposal |
| A child from a caller, kept by other code, reassigned, or added in a loop after one creation | Unresolved |
| A list on a record, because a `with` copy shares it | Unresolved |
| A list that is replaced, aliased or exposed as a List, or that uses `AddRange` or replaces a slot | Unresolved |
| Two lists with the same element type | Unresolved |

Each unresolved edge lists its `reasons`, and the evidence points to the source location. A type affected by an unresolved edge names that field. A list of strings or primitive values is skipped, because it holds values. Nested, abstract and generic element types are not ranked, so their edges stay unresolved.

This is evidence, not proof. A cast from a read-only interface back to a list, a child constructor that shares its own instance, a cloned owner, and code that keeps a child after it was returned or read back from the list are outside the analysis.

An edge within a cycle, including a type owning itself, carries `ownership-cycle` evidence. An edge to a child with competing root or owner evidence carries `ownership-conflict`. Both cases need review before selecting either endpoint. External element types use the assembly-qualified form `Other::Shop.Line` to keep them distinct from local candidates. Unrecognized collection shapes, ORM cascades and runtime persistence are outside this analysis.

Root status uses the first applicable result.

| Status | Evidence |
|---|---|
| Conflict | Multiple owners, or a proposed child with its own marker, Save or repository contract, or bound instance Save call |
| Declared | Exact configured marker |
| Candidate | Convention marker |
| Inferred | Identity, transition and a Save or repository contract without an observed owner or unresolved relationship |
| Uncertain | Insufficient evidence |

## Preview and approve

Use [the Stock example](examples.md) to see how `adopt --entity` previews the effect on counts before you apply a selection. A successful `discover` result only describes the evidence and proposal.

**D · Explicit selection.** If the project is unconfigured, first review what [init](cli-reference.md) will change and run it separately. Repeat `--entity` to include several exact names. Omit any you reject.

```sh
ch-arch discover --project Shop.Domain/Shop.Domain.csproj --entity Shop.Stock --format json
```

Inspect `proposal.before`, `proposal.after` and `proposal.diff`. The preview includes the entire policy, including comments. Keep the report private if the policy or source names are sensitive. Without approval the tool leaves the policy alone. To accept, replace the placeholder with the reviewed `proposal.approval` digest.

```sh
ch-arch discover --project Shop.Domain/Shop.Domain.csproj --entity Shop.Stock --approve REVIEWED_SHA256
ch-arch validate
ch-arch check
```

The tool rescans and compares the tool version, policy path, old and proposed contents, and collected evidence. Approval also covers the selected compilation's source paths, text checksums and preprocessor symbols, including generated C# files. Changing `Count++` to `Count--` requires a fresh preview even when the score and source locations stay the same. A stale digest or an ineligible selection refuses the whole edit. The CLI validates the updated YAML and rechecks the original bytes before replacing it. The digest identifies a proposal. Repository permissions and code review still govern who may edit the policy.

Strict remains the default. Approval opts the file into [Pragmatic](policy-reference.md) or extends its list. Eligible direct self-writes become FC012M for review. Ordinary builds become advisory under the default Pragmatic policy. Keep `check` in CI to enforce other restrictions. No baseline is updated.

**E · Regression coverage.** The [release tests](../tests/product/test_release.py) install the actual package into a temporary consumer and exercise the graph, marker resolution, JSON and HTML parity, rejected edits, stale approval and enforcement before and after an approved change.
