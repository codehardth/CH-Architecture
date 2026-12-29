# CH.Architecture for VS Code

Open a trusted repository folder, run **CH.Architecture: Check Architecture** and select a rule in **Problems** to jump to the source. For example, `FC012` on `DateTime.UtcNow` in Core means the caller should read the clock and pass the value into Core.

With a matching CLI, version 0.1.2 shows guidance for clock reads, GUID generation, random draws, external list mutations, mutable static state and unresolved runtime calls. Problems includes the member, operation, evidence, possible impact, suggested fix, example and test. For FC012U, inspect the actual implementation before moving any work. Older reports can omit guidance. The extension does not edit the project.

## Set up

1. Install VS Code 1.92 or later and a .NET SDK supported by the project. Download the **CH-Architecture-vscode** artifact from the [product workflow](https://github.com/codehardth/CH-Architecture/actions/workflows/product.yml). Extract it and run **Extensions: Install from VSIX…** with the included VSIX.
2. Open the repository root. Use the [CLI setup guide](https://github.com/codehardth/CH-Architecture/blob/main/docs/getting-started.th.md) to install the matching CLI and analyzer. With a committed tool manifest run `dotnet tool restore`. Confirm `dotnet tool run ch-arch --version` works from this folder. For a global installation, set `chArchitecture.tool` to `global` and check `ch-arch --version` on PATH.
3. Use **CH.Architecture: Open Policy** to open `architecture.yaml`. For a new Core project without a policy, review and run `dotnet tool run ch-arch init --template fcis --project Domain/Core.csproj` with your project path. This command updates the project and creates the policy.
4. Optionally install **YAML by Red Hat** for offline completion and hover descriptions in `architecture.yaml` and `architecture.yml`. The VSIX includes the schema from the same build as the CLI. For custom names see the [schema association instructions](https://github.com/codehardth/CH-Architecture/blob/main/docs/policy-reference.md#editor-and-validation).

## Check a change

Save your work first. Open the Command Palette and search for **CH.Architecture**.

- **Validate Policy** checks configuration, paths and exceptions without building. For `SPEC008`, remove the expired exception and fix the finding or review its scope, reason and new expiry.
- **Check Architecture** runs the CLI rules for a Core project or solution. It can restore packages and run project code through MSBuild. Only run it in a trusted build environment.
- **Show Output** shows results and the reasons and expiry dates of exceptions. **Policy Help** opens this guide offline. **Clear Diagnostics** cancels pending results and removes the extension's markers in all folders.

A check can pass, block, require review or fail to complete. A successful validation covers configuration only. A finding without a usable local file appears at the policy. Summarized groups show the first location and occurrence count. Each folder shows its latest run. Editing the policy or a checked source in VS Code clears stale markers and cancels a check that is still running, including its build. Rerun after changes and keep CI checks enabled.

## Folder settings

Commands use the active workspace folder or prompt you to choose one. Right-click a YAML file in Explorer to check or validate it once. Policy paths use forward slashes relative to the workspace root. Project paths are relative to that root even for nested policies. Use regular files inside the workspace without symbolic links.

To use a custom policy and validate only that file on save, merge these entries into your folder settings.

```json
{
  "chArchitecture.policy": "ci/core.yaml",
  "chArchitecture.validateOnSave": true
}
```

Save validation defaults to off. The extension never starts an architecture check on save or on startup. It requires a trusted, filesystem-backed workspace and runs the CLI on the workspace host.
