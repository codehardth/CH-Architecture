# Policy reference · architecture.yaml v1

[Getting started in Thai](getting-started.th.md) · [CLI](cli-reference.md) · [Diagnostics](diagnostics.md) · [Schema source](../src/product/schemas/architecture.v1.schema.json) · [ภาษาไทย](policy-reference.th.md)

Use one policy file for each scope and always run from the repository root. The examples use `ch-arch` for a global tool. With a local tool, use `dotnet tool run ch-arch` instead.

| Key | `fcis-core` | `solution` |
|---|---|---|
| `version`, `profile` | `1` and `fcis-core` | `1` and `solution` |
| `project`, `unresolved` | Required. The path of the Core, and `review` or `block` | Not allowed |
| `dependencies.allowProjects` | Omit the whole section to turn AR004 off, or use `[]` to forbid every direct reference | Use the rules in `projects` instead |
| [`ddd.aggregateRoots`](discovery.md) | Optional discovery markers. No effect on check decisions | Not allowed |
| `purity`, `acceptedGenerators` | Optional. See the example below | Not allowed |
| `solution`, `projects` | Not allowed | Required. The solution file and every member |
| `projects[].project`, `projects[].allowProjects` | Not allowed | Both keys are required for each member |
| `exceptions` | AR004, FC012U, FC012M, FC012G | AR004 |

### Example policy for a Domain with entities

```yaml
version: 1
profile: fcis-core
project: Domain/Core.csproj
unresolved: review
dependencies:
  allowProjects: []
purity:
  profile: pragmatic
  entities: [Shop.Domain.Order]
```

Use [adopt to preview a selection](ddd-guide.md#predict-the-effect) before writing the policy. Without `purity`, the Strict profile applies and blocks prohibited state changes. With `profile: strict` inside `purity`, `entities` is not allowed. Pragmatic needs the full name of at least one existing class, with exact case and no wildcards. Only [direct state changes that qualify](diagnostics.md#writes) become `FC012M`, including storage inherited from a base class in the same project. Clock reads stay `FC012`, and a name that matches no supported class gives `SPEC007`. See [where the mutation boundary lies](../research/fcis/poc-14b/README.md#policy-decision).

`unresolved: block` turns a result that needs review into a block, including `FC012M` and generators that are not accepted yet. [acceptedGenerators](diagnostics.md#generated-code) takes exact assembly names, after someone has reviewed the generated code.

**Ordinary builds.** In the Pragmatic profile, an ordinary build shows purity findings as information, so use `check` for the decision in CI. The [MSBuild targets](../src/product/Purity/CH.Architecture.Purity.targets) of an ordinary build read the nearest `architecture.yaml` from the project folder upwards. Selecting `--policy ci/core.yaml` affects only that CLI command.

## Time-limited exceptions

Use a top-level `exceptions` list for a temporary migration. Every entry needs a nonblank, single-line `reason` and an `expires` date in `YYYY-MM-DD` form with a Gregorian (CE) year. The date is the **last valid UTC day**, inclusive. The CLI reads the clock once per invocation. Omitting the list keeps existing policies unchanged.

```yaml
version: 1
profile: fcis-core
project: Domain/Core.csproj
unresolved: block
dependencies:
  allowProjects: []
exceptions:
  - rule: AR004
    project: Domain/Core.csproj
    target: Store/Store.csproj
    reason: "CH-42 moves storage access to the shell"
    expires: "2027-03-31"
```

This permits only the direct reference from Core to Store. In a solution policy use the same list alongside `projects`, and name two distinct solution members. An edge already allowed by `allowProjects` is invalid here. Cycles still block.

For a Core warning, run `ch-arch baseline create --baseline review.json` with a fresh file name. Review the finding and copy `rule`, `file`, `subject` and `detail` from its `findings[].key`. Add the source `project`, `reason` and `expires`. Leave out `severity` and `target`. Keep the digest quoted. For example, this entry matches one specific callback in the example project.

```yaml
exceptions:
  - rule: FC012U
    project: Domain/Core.csproj
    file: Domain/Quote.cs
    subject: "M:Quote.Read(System.Func{System.Int32})"
    detail: "ef704b2405e46d947c347383eb3bba2cd987fc2277af70edccff3916c43b6c60"
    reason: "CH-43 replaces the reviewed callback with its computed value"
    expires: "2027-03-31"
```

- Only warnings for FC012U, FC012M (Pragmatic entity writes) and FC012G (one generator's reviewed set of operations) qualify. Matching uses the physical source identity from the [baseline](baseline.md), including the enclosing member and operation digest. For FC012G the generator name fills both `file` and `subject`. Changes to the operation set require fresh review. Moving the file or renaming the member also changes the identity, so copy the new key in the same pull request. One entry covers one occurrence. Duplicate keys are rejected even when reasons differ, so a member that repeats the same operation keeps a finding. An FC012U that the project raises to an error, for example with `TreatWarningsAsErrors`, does not qualify.
- `validate` checks structure and dates without building. It reports entries as `configured`. A scan reports `applied` with the original finding or `unused` when there is no match. Find them under `exceptions` in JSON, `runs[0].properties.exceptions` in SARIF and Evidence in HTML. Remove unused entries. The compiler and ordinary builds still enforce their own rules. Direct FC012 violations, AR002, configuration errors and incomplete checks cannot be waived.
- Starting the next UTC day, even an unused exception fails with SPEC008 and exit 2. The CLI checks dates before a baseline can be written, including with `--accept-new`. Baselines count remaining findings. A gate enforces expiry on the proposed policy and reconstructs the old allowance on the base so a repair PR can run. Removing an exception while keeping the violation exposes it as an addition. Changing the policy still triggers GATE003 review.
- Run checks regularly to catch expiry even when the code is unchanged. Existing `allowProjects`, `acceptedGenerators` and `purity.entities` remain independent configuration. If an entry should be temporary, remove any standing permission for it first. The editor checks the shape. The CLI checks calendar validity, expiry and duplicate identities.

## Editor and validation

Use the [v1 JSON Schema](../src/product/schemas/architecture.v1.schema.json) bundled with your installed CLI. With a local tool manifest run these commands from the consumer root.

```bash
dotnet tool run ch-arch schema > architecture.schema.json
dotnet tool run ch-arch validate
dotnet tool run ch-arch validate --policy ci/core.yaml --format json
```

The last command assumes you have a second policy. In VS Code install **YAML by Red Hat** (`redhat.vscode-yaml`). Add this comment at the top of `architecture.yaml` for offline completion, descriptions and diagnostics.

```yaml
# yaml-language-server: $schema=./architecture.schema.json
```

The comment resolves relative to the YAML file. For `ci/core.yaml` use `../architecture.schema.json`. Project paths always resolve from the repository root. As an alternative, merge the following association into your workspace's `.vscode/settings.json`. Target just your product policies, since unrelated YAML files may use other formats.

```json
{
  "yaml.schemas": {
    "./architecture.schema.json": ["architecture.yaml", "ci/core.yaml"]
  }
}
```

Commit the exported file with the association and regenerate it on CLI upgrades. Neither `init` nor `validate` edits editor settings.

| Command | What it verifies | Exit codes |
|---|---|---|
| `schema` | Exports the installed Draft 7 schema to stdout. No policy is required. | 0 on success |
| `validate` | Uses the same policy reader as `check`, including YAML syntax, required keys, duplicate entries, project existence, self-references and symlinks. No restore, MSBuild evaluation or compilation. | 0 valid, 2 invalid or unreadable |
| `check` | Evaluates the solution graph or builds the selected Core and evaluates rules. | 0 pass, 1 block, 2 incomplete, 3 review |

The editor checks structure. Only the CLI can check the actual files and enforce source-level rules such as unquoted `version: 1`, prohibited aliases and the 64 KiB limit. Quote a path or generator name that starts with a digit, for example `project: "3rdParty.Core/3rdParty.Core.csproj"`. The editor accepts it without quotes, but the CLI reports SPEC004. A valid policy does not guarantee a valid project, analyzer installation or rule compliance. Keep `check` in CI. Both commands accept `--policy` and `--format text|json|sarif|html`. Validation reports use `operation: validate` and an empty `covered` list.

## Policy selection

Run `ch-arch check` in the repository root to use `architecture.yaml`. To select a complete policy for CI, run `ch-arch check --policy ci/core.yaml --format json`. Options can appear in either order. Paths in both policies start at the repository root. A selected file replaces the default for that invocation. The CLI does not merge policies or write changes during a check. Choose the policy explicitly in trusted CI configuration.

```yaml
version: 1
profile: fcis-core
project: src/Shop.Core/Shop.Core.csproj
unresolved: review
dependencies:
  allowProjects:
    - src/Contracts/Contracts.csproj
```

- Omit `dependencies` for the original purity coverage. Set `allowProjects: []` to forbid all project references. A nonempty list permits existing projects by exact, case-sensitive path. Entries are optional dependencies, so an unused permission creates no finding.
- The CLI reads evaluated `ProjectReference` items from the same Release build as purity. An unlisted target produces AR004 even when unused. The location is the selected project because a reference may originate in an import. Only direct references count. If Core references Contracts and Contracts references Shared, Shared does not need an entry, even though the SDK makes its types available to Core. Direct assembly references (`<Reference>` with a `HintPath`), package dependencies, observed type usage and solution traversal are outside its scope, so a DLL reference to an unlisted project passes.
- Text, JSON and SARIF share the same diagnostics and exit code. JSON and SARIF identify an explicitly selected policy and include AR004 in `covered` when checked. A forbidden reference and FC012U yield both findings and exit 1. Incomplete evidence yields exit 2 with no claimed coverage.
- Use repository-relative `.yaml` or `.yml` files and forward slashes. Parent traversal and symlinks are rejected. A missing or invalid selection fails the check. FCIS `init` and ordinary builds still use `architecture.yaml`. Both `check` and `validate` accept an alternate policy. If it selects a different project, add the analyzer reference to that project by hand. AR006 prints the exact element.

## Solution dependencies

Run in a trusted checkout with .NET SDK 10 or 11. Restore your dependencies first so MSBuild can see generated imports. Use a separate policy if you already have a Core check.

```bash
ch-arch init --template solution --solution Shop.slnx --policy solution.yaml
# Edit the permitted direct targets, then run both commands.
ch-arch validate --policy solution.yaml
ch-arch check --policy solution.yaml --format sarif > dependencies.sarif
```

Every member of the `.sln` or `.slnx` must be a C# project. One member of another type, such as `docker-compose.dcproj` or an `.fsproj`, stops `init`, `validate` and `check` with SPEC004, because skipping it would leave a gap in the graph. Use a separate solution file with only the C# projects in that case. `init` lists every member with an empty allowlist and needs the policy's folder to exist. Existing references earn no automatic permission. It preserves an existing policy for that solution and refuses a different scope. Omit `--policy` to use `architecture.yaml`. No analyzer installation or project edits are required for this profile.

```yaml
version: 1
profile: solution
solution: Shop.slnx
projects:
  - project: Domain/Core.csproj
    allowProjects: []
  - project: IO/Store.csproj
    allowProjects: [Domain/Core.csproj]
  - project: Web/Api.csproj
    allowProjects: [IO/Store.csproj]
```

Use exact case-sensitive paths relative to the repository root, including when the solution is in a subdirectory. List every member once. Allowed targets must belong to the solution. Adding or removing a project requires updating the policy. Validation reads membership with Microsoft.VisualStudio.SolutionPersistence and runs no MSBuild processes.

`check` evaluates each single-target C# project with `Configuration=Release` and `SolutionDir`. It reads direct `ProjectReference` items from MSBuild evaluation, including imported and unused references. It runs no restore, build or compiler targets. References added by running targets, solution build-order entries, per-project solution configuration mappings, package/DLL references and type usage are outside this check. Keep `fcis-core` as a separate check for purity.

- AR004 blocks a direct edge outside the source project's allowlist, including edges leaving the solution. An indirect dependency needs no entry.
- AR002 blocks a cycle even when every edge is permitted. Projects that can reach each other form one group. The report shows one example path per group. Breaking that path can reveal another one in the same group.
- A complete scan includes the observed adjacency list in JSON `projects` and SARIF `runs[0].properties.projects`. A violation returns 1. Unsupported members, missing policies and incomplete evaluation return 2 with empty coverage. Multi-target projects require per-framework evaluation and currently fail the scan.
