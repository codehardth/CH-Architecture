# ตรวจสถาปัตยกรรมใน CI/CD

[เริ่มติดตั้ง](getting-started.th.md#install) · [CLI](cli-reference.md) · [Baseline](baseline.md) · [ขั้นตอนออกแพ็กเกจ](product.md)

ตัวอย่างสำหรับ repo แอปที่ทีมเชื่อถือได้ ใช้ Linux, Bash และ .NET SDK ที่ตรงกับแอป ให้ review การเปลี่ยน policy และ tool manifest พร้อมโค้ดเสมอ MSBuild รันโค้ดจากโปรเจกต์ได้ เลือก runner แยกสำหรับโค้ดที่ยังไม่ได้รับความไว้วางใจและอย่าส่ง credentials เข้า build นั้น

## Consumer CI

Use a successful main build or approved release. Configure the same trusted NuGet feed for tool installation and project restore.

| Feed | Source | `version` |
|---|---|---|
| Workflow artifact | Its extracted folder, available on every machine and runner | `version` in `manifest.json` |
| GitHub Packages, after the first release | `https://nuget.pkg.github.com/codehardth/index.json` with a token | The version listed on the package page, the same for both packages |

### GitHub Packages access

GitHub Packages [requires a token to install NuGet packages](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry), including public ones. On a developer machine, use a personal access token (classic) with only the `read:packages` scope. The account also needs read access to both packages while they are private.

Add the source to the `packageSources` section of the consumer's `NuGet.Config` and commit it without credentials.

```xml
<add key="ch_arch" value="https://nuget.pkg.github.com/codehardth/index.json" />
```

Supply the token through the [environment variable that NuGet reads for this source](https://learn.microsoft.com/en-us/nuget/consume-packages/consuming-packages-authenticated-feeds). The suffix must match the source key exactly. NuGet ignores a misspelled name or malformed value without a message, and restore then fails with 401.

```bash
read -rsp "Token: " token
export NuGetPackageSourceCredentials_ch_arch="Username=YOUR_GITHUB_LOGIN;Password=$token"
```

### Install and initialize

Set `version` in the current shell. For a workflow artifact with the source already configured, run the following line. For GitHub Packages use the exact version on the package page instead.

```bash
version=$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["version"])' "$HOME/ch-product/manifest.json")
```

```bash
# Once in the consumer repository, create a tool manifest if missing.
dotnet new tool-manifest
dotnet tool install --local CH.Architecture --version "$version"
dotnet tool run ch-arch init --template fcis --project src/Shop.Core/Shop.Core.csproj
```

Commit the tool manifest, analyzer reference, policy and any updated lock files. On each build run the following from the consumer root and retain the report even on failure.

```bash
dotnet tool restore
dotnet tool run ch-arch check --format sarif > architecture.sarif
```

### GitHub Actions

This workflow checks the default Core policy on a manually selected trusted revision. It collects both reports and keeps the exit code when a check blocks. It assumes the GitHub Packages source above. In another repository, `GITHUB_TOKEN` works only after a package administrator adds that repository under **Manage Actions access** for both packages. Otherwise store a `read:packages` token as a secret and use it instead.

```yaml
name: Check Core
on: workflow_dispatch
jobs:
  architecture:
    runs-on: ubuntu-latest
    permissions:
      contents: read
      packages: read
    env:
      NuGetPackageSourceCredentials_ch_arch: Username=${{ github.actor }};Password=${{ secrets.GITHUB_TOKEN }}
    steps:
      - uses: actions/checkout@v4
        with:
          persist-credentials: false
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '10.0.x'
      - run: dotnet tool restore
      - name: Check Core
        shell: bash
        run: |
          json=0
          sarif=0
          dotnet tool run ch-arch check --format json > architecture.json || json=$?
          dotnet tool run ch-arch check --format sarif > architecture.sarif || sarif=$?
          if [ "$json" -ne "$sarif" ]; then exit 2; fi
          exit "$json"
      - uses: actions/upload-artifact@v4
        if: always()
        with:
          name: architecture-reports
          path: |
            architecture.json
            architecture.sarif
```

Exit codes are 0 for pass, 1 for block, 2 for an incomplete check and 3 for review. A version mismatch requires repairing the tool and analyzer pair before relying on the result.

### Azure Pipelines

ตัวอย่างสำหรับ Azure DevOps Services ใช้ Linux agent ที่เข้าถึง feed ได้และมี local tool manifest อยู่ใน repo หากใช้ artifact ให้เตรียมโฟลเดอร์แพ็กเกจที่แตกไฟล์แล้วและตั้ง NuGet source ให้ agent ก่อนขั้น restore หากใช้ private feed ให้ตั้งการยืนยันตัวตนผ่านระบบของทีม แทนที่ `Shop.slnx` ด้วยชื่อจริง ตัวอย่างนี้ตรวจทั้งสอง policy และเก็บ JSON แยกไฟล์แม้มีการบล็อก

```yaml
pool:
  vmImage: ubuntu-latest
steps:
  - checkout: self
    persistCredentials: false
  - task: UseDotNet@2
    inputs:
      packageType: sdk
      version: '10.0.x'
  - bash: |
      set -eu
      mkdir -p reports
      dotnet tool restore
      dotnet restore Shop.slnx -m:1
      core=0
      graph=0
      dotnet tool run ch-arch check --format json > reports/core.json || core=$?
      dotnet tool run ch-arch check --policy solution.yaml --format json > reports/solution.json || graph=$?
      for code in "$core" "$graph"
      do
        case "$code" in
          0|1|3) ;;
          *) exit 2 ;;
        esac
      done
      for code in 1 3
      do
        if [ "$core" = "$code" ] || [ "$graph" = "$code" ]; then exit "$code"; fi
      done
      exit 0
    displayName: Check Core and solution
  - task: PublishPipelineArtifact@1
    condition: succeededOrFailed()
    inputs:
      targetPath: '$(System.DefaultWorkingDirectory)/reports'
      artifact: architecture-reports
```

จัดลำดับผลเมื่อมีหลาย policy โดยให้การตรวจที่ไม่สมบูรณ์มาก่อน block และ review เช่น Core ได้ 3 แต่ Solution ได้ 1 ให้หยุดด้วย 1 หาก restore ล้มเหลวจะยังไม่มีรายงานจาก CLI ดู [การติดตั้ง SDK](https://learn.microsoft.com/en-us/azure/devops/pipelines/tasks/reference/use-dotnet-v2) และ [การเก็บ Pipeline Artifact](https://learn.microsoft.com/en-us/azure/devops/pipelines/tasks/reference/publish-pipeline-artifact-v1)

## กำหนดเกณฑ์ของทีม

```mermaid
flowchart TD
    Start["Restore tool และ dependencies"] --> C["ตรวจ Core"]
    Start --> S["ตรวจ Solution"]
    C --> Reports["เก็บผลและรหัสของทั้งสองรอบ"]
    S --> Reports
    Reports -->|มี exit 2| Stop["ตรวจ policy และสภาพแวดล้อม"]
    Reports -->|ตรวจครบ| Choice{"ผลที่ต้องจัดการก่อน"}
    Choice -->|1| Fix["แก้โค้ดที่ผิดกฎ"]
    Choice -->|3| Review["ให้คนตรวจ"]
    Choice -->|0 ทั้งสองรอบ| Next["รันเทสต์ขั้นต่อไป"]
```

- ระบบใหม่ใช้ `check` เป็นเกณฑ์ผ่าน ตัวอย่างด้านบนถือทุก nonzero เป็นขั้นตอนที่ไม่ผ่าน แม้จะเป็น `review`
- หากทีมทยอยแก้ระบบเดิม ให้เก็บรายงานเต็มและใช้ [baseline diff](baseline.md) เป็นขั้นแยกเมื่อทีมต้องการติดตามปัญหาที่เพิ่มจาก snapshot อย่าใช้ `baseline update --accept-new` อัตโนมัติใน CI
- ผลจาก baseline ขึ้นกับไฟล์ที่อยู่ใน checkout ต้องรีวิวการเปลี่ยน policy และ snapshot ด้วย หากต้องการตรวจสิ่งที่ PR เพิ่มโดยตรง ให้ใช้ [gate](#pull-request-gate)

ตัวอย่างทั้งสองเป็น YAML สำหรับนำไปปรับใน repo แอป แยกจาก [workflow สำหรับสร้างแพ็กเกจของโครงการ](../.github/workflows/product.yml)

## Pull request gate

สมมติว่า PR แยกจาก `main` ที่ A ต่อมามีคนเพิ่มงานที่ B บน `main` และผู้เขียน PR ส่ง commit C ให้ระบุ B เป็น `--base` และ C เป็น `--head` เครื่องมือจะหา A แล้วเทียบ A กับ C เพื่อแยกผลของ PR ออกจากงานที่เข้า `main` ภายหลัง

```mermaid
flowchart TD
    A["A · จุดแยกสาขา"] --> B["B · ปลาย main"]
    A --> C["C · ปลาย PR"]
    B -->|base| Find["หา merge base"]
    C -->|head| Find
    Find --> Old["สแกน A ด้วย policy ของ A"]
    C --> New["สแกน C ด้วย policy ของ C"]
    Old --> Diff["เทียบรายการและ policy"]
    New --> Diff
    Diff --> Result["ผลของ PR และ exit code"]
```

| ต้องการตรวจอะไร | คำสั่ง | ข้อมูลที่ใช้ |
|---|---|---|
| ทุกปัญหาในโค้ดขณะนี้ | `check` | ไฟล์บนเครื่อง รวมการแก้ที่ยังไม่ commit |
| สิ่งที่เพิ่มจากรายการเดิมที่ทีมบันทึก | `baseline diff` | ไฟล์บนเครื่องกับ snapshot ที่เลือก |
| สิ่งที่เพิ่มใน PR | `gate` | สแกนสอง commit ใหม่โดยไม่อ่านจำนวนที่ยอมรับไว้ใน baseline |

Run the installed tool from a Git repository root. `--base` is a commit on the target branch, normally its tip. `gate` scans the merge base of that commit and the head, so later work on the target branch is never attributed to the pull request.

```bash
BASE_SHA=$(git rev-parse origin/main)
ch-arch gate --base "$BASE_SHA"
ch-arch gate --base "$BASE_SHA" --policy solution.yaml --format json
```

For CI, supply full commit IDs from the trusted event. Fetch the full history first, for example with `fetch-depth: 0` in `actions/checkout`, because a shallow clone has no merge base. A merge result and the contributor's head can differ, so pass the intended head explicitly.

```bash
ch-arch gate --base "$BASE_SHA" --head "$HEAD_SHA" --format sarif > gate.sarif
```

The CLI compares the trees of the merge base and the head. It resolves the default head to the current commit once. It reads Git blobs into fresh directories and runs the same installed checker on each. Local edits, the staging area, untracked files, export filters and allowances in a PR's baseline do not supply the comparison evidence. No baseline file is required or updated.

The solution profile restores packages in each snapshot before evaluating it, because packages can add project references. A failed restore returns 2. The exception is a project cycle, which NuGet cannot restore. A new cycle still returns 1.

Each commit is scanned with its own copy of the selected policy. If the bytes differ, including comments and line endings, the result contains a `GATE003` warning and requires `review` unless a new violation blocks or the scan fails. This lets one commit add a project together with its policy entry. A looser policy can hide additions and a stricter one can report existing code as added, so review the policy diff. A policy missing from either commit returns 2. Use `check` in the pull request that introduces it.

A finding counts as moved, and not as added, when the same rule and operation disappears elsewhere and either the file or the containing member is unchanged. This covers renaming a file, or changing the name or signature of a method. Changing both at once gives an addition. Replacing a violation with an identical one in the same file also counts as moved. `baseline diff` does not pair moved findings.

| Exit | Status | Meaning |
|---|---|---|
| 0 | `pass` | No added occurrences and the same policy, even if old findings remain. |
| 1 | `block` | Added errors or new warnings covered by `unresolved: block`. |
| 2 | `check-failed` | Invalid Git input, missing policy, different profile, failed restore or incomplete scan. |
| 3 | `review` | Only new warnings requiring review, or a changed policy without new errors. |

Text, JSON and SARIF show only additions, and `GATE003` if it applies, after a complete comparison. JSON uses `operation: gate` and a `gate` object with `base` (the scanned merge base), `requestedBase`, `head`, `baseStatus`, `headStatus`, `total` (existing, added, resolved), `moved` and `policyChanged`. Moved findings are outside the totals. SARIF stores that object under `runs[0].properties.gate`. For example, an old error and one new review warning give a head scan of `block` and a gate verdict of `review`. An incomplete comparison returns diagnostics and empty coverage. Use `check` for a full report. The [baseline identity rules](baseline.md#how-matching-works) apply, including duplicate counts and individual edges in cycles. Locations for identical occurrences are examples, since their exact correspondence is unknowable.

Use a trusted tool installation and a disposable build environment without credentials for executing project code. MSBuild runs for both revisions. Temporary directories separate inputs but provide no process isolation. Allow space for both trees and build outputs. Both commits must work with the installed tool and matching analyzer version. Gate requires ordinary tracked files with UTF-8 paths. Symlinks, submodules, paths with control characters, backslashes or colons, and builds that depend on Git metadata or checkout filters are unsupported. Make package feeds and SDKs available from the temporary builds. `GATE001` identifies a Git input problem and includes Git's own error. `GATE002` identifies a missing policy or a scope mismatch. `GATE003` reports a changed policy.
