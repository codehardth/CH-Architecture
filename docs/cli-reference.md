# ch-arch · CLI reference

[Install in Thai](getting-started.th.md#install) · [Policy](policy-reference.md) · [Diagnostics](diagnostics.md) · [CI/CD](ci-cd.md) · [ภาษาไทย](cli-reference.th.md)

Run from the root of an application repository that you trust. The examples use a global tool. If the team has committed a tool manifest, run `dotnet tool restore` and then `dotnet tool run ch-arch` instead of `ch-arch`.

## Commands

Square brackets mark optional parts and `|` separates choices. See the [argument parser of this version](../src/product/Cli/Program.cs), or run `ch-arch --help` on the installed tool.

[Agent hooks](agents.md) · Only `--format llm` accepts `--max-items 1..100` (default 15) and `--include-warnings`. Repeat `--protect` for each custom path with `gate --guardrails`.

```text
ch-arch --help
ch-arch --version
ch-arch init --template fcis [--project path/to/Core.csproj]
ch-arch init --template solution --solution path/to/App.slnx [--policy path/to/solution.yaml]
ch-arch schema
ch-arch validate [--policy path/to/policy.yaml] [--format text|json|sarif|html]
ch-arch check [--policy path/to/policy.yaml] [--format text|json|sarif|html|llm]
ch-arch gate --base commit-sha [--head commit-sha] [--policy path/to/policy.yaml] [--guardrails [--protect path ...]] [--format text|json|sarif|html|llm]
ch-arch adopt --project path/to/Domain.csproj [--policy path/to/policy.yaml] [--baseline path.json] [--entity Namespace.Type ... | --approve-baseline digest] [--format text|json|html]
ch-arch discover --project path/to/Domain.csproj [--policy path/to/policy.yaml] [--entity Namespace.Type ...] [--approve digest] [--format text|json|html]
ch-arch dashboard --input team.json [--format html|json]
ch-arch baseline create|update [--policy path/to/policy.yaml] [--baseline path.json] [--format text|json]
ch-arch baseline diff [--policy path/to/policy.yaml] [--baseline path.json] [--format text|json|llm]
```

| Command | What it does | Files it affects |
|---|---|---|
| `init --template fcis` | Selects the only Core, named `Core` or ending in `.Core`. If there is none, it can select the only C# project in the repository. | Creates `architecture.yaml`, and adds or reuses the analyzer reference in the project |
| `init --template solution` | Reads the members of a `.sln` or `.slnx`. Every allowlist starts empty. | Creates only the YAML. Use `--policy` to keep it apart from the Core policy |
| `schema` | Writes the JSON Schema bundled with the CLI to stdout | Use `> architecture.schema.json` to save it |
| `validate` | Reads the policy and checks paths and solution members | Runs no MSBuild or restore |
| `check` | Checks the Core code or the project graph, depending on the profile | Can create build output for a Core. Never changes the policy or baseline |
| `gate` | Compares findings between the [merge base and the head](ci-cd.md#pull-request-gate) | Uses files from Git in temporary folders. Ignores the baseline and uncommitted changes |
| [`adopt`](adoption.md) | Assess a project, review entities and preview debt | Can create a first baseline only with matching approval |
| [`discover`](discovery.md) | Build and inspect entities, aggregate roots and ownership | Only a matching `--approve` can update the policy |
| [`dashboard`](dashboard.md) | Combines saved check and gate reports or [compares analyzer benchmarks](dashboard.md#accuracy) | Only reads the reports and prints HTML or JSON |
| `baseline create` | Scans and records the current findings, including warnings | Creates a new file and never overwrites one |
| `baseline diff` | Scans and compares with the recorded findings | Never writes the snapshot |
| `baseline update` | Scans and removes resolved findings. Any addition refuses the whole update | Writes only when the update is allowed |

## Options

| Option | Meaning |
|---|---|
| `--approve-baseline` | Use the digest from adopt to create the first snapshot. Cannot be combined with `--entity` |
| `--entity`, `--approve` | Repeat the exact type selector to preview a set. Supply the preview digest to approve it |
| `--project` | Required for `discover` and `adopt`. Selects the project for `init --template fcis`, especially in a repository with several Cores |
| `--solution` | Required after `init --template solution` |
| `--policy` | Selects one YAML file instead of `architecture.yaml`. Policies are never merged. Works with solution init, discover, adopt, validate, check, gate and baseline |
| `--format` | `text` by default. Use `json` for scripts or `sarif` for review tools. Use `html` for an offline report. Only validate, check and gate support SARIF. Discovery and adoption also support HTML. Dashboard defaults to HTML and also accepts JSON. Use `llm` with check, baseline diff or gate |
| `--input` | Required for dashboard. The JSON file that [lists the repositories and their reports](dashboard.md) |
| `--base` | Required for gate. The full SHA of a commit on the target branch. The tool finds the merge base |
| `--head` | The full SHA of the commit to check with gate. HEAD by default |
| `--baseline` | `architecture.baseline.json` by default. Use a separate `.json` file for each scope |
| `--accept-new` | Only for `baseline update`, after reviewing the additions. Records every current finding |

Write paths from the repository root with `/`. Avoid symlinks, absolute paths and `./` or `../` segments. Create the target folder of a policy or baseline first.

## Exit codes

| Command | 0 | 1 | 2 | 3 |
|---|---|---|---|---|
| `adopt` | pass | block | scan failed or write refused | review |
| `discover` | Completed | — | Failed or refused | — |
| `validate` | Valid file | — | Invalid or unreadable | — |
| `check`, team dashboard | pass | block | check-failed | review |
| Standalone accuracy dashboard | rendered | — | invalid input | — |
| `gate` | No additions, policy change or guardrail warnings | New blocking findings | Cannot compare | New warnings, changed policy or guardrail warnings without a block |
| `baseline create` | Created | — | Cannot create | — |
| `baseline diff` | No additions | Additions | Cannot compare | — |
| `baseline update` | Updated | Additions that are not accepted | Cannot update | — |

`baseline diff` also counts new warnings as additions, so it can return 1 while `check` returns 3. See the [worked comparison](baseline.md).

## Save reports

Assume a Core policy at the root and a solution policy in `solution.yaml`. Run each command as a separate step to keep its exit code.

```bash
ch-arch validate --policy solution.yaml
ch-arch check --policy solution.yaml --format json > dependencies.json
ch-arch check --format sarif > core.sarif
```

Read `status` before `diagnostics`, and [check whether the report was summarized](diagnostics.md#large-reports). In the JSON of a successful baseline command, read `scanStatus` and `exit` separately.

## HTML reports

```bash
ch-arch check --format html > architecture.html
ch-arch gate --base "$BASE_SHA" --format html > changes.html
```

Set `BASE_SHA` to the full target commit ID. Run each command separately to preserve its exit code. Save the file even when CI reports a block, review or failure.

Open the file offline. Search by path, rule or message, narrow by severity and select a location to link to that entry within this copy of the report. Project references link to the corresponding solution members. **Download JSON** saves the same scan without rebuilding. With JavaScript disabled, all entries remain readable.

For `gate`, the diagnostics list covers additions, policy changes and optional [guardrail warnings](agents.md#guarded-pr-comparison). See Comparison for the status of each snapshot. A passing gate can have a blocked head if those findings already existed. A `validate` report covers configuration only. Summarized entries show the first location and occurrence count. Review paths and messages before sharing the file.
