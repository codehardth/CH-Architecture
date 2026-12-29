# POC-14R · Pure attribute discovery

[Marker rules](Core/Markers.cs) · [Roslyn binding](Discovery.cs) · [Cases](cases.json) · [Recorded declarations](results/evidence.json) · [Plan](../../../ROADMAP.md#method-purity-contracts-and-inference)

Which `[Pure]` declarations can be trusted as a statement about a method? The probe binds every attribute with Roslyn and compares the class it resolves to, including the assembly that declares it. It never compares source text. A declaration is only a claim. [POC-14S](../poc-14s/README.md) checks the implementation.

| Standing | Meaning | Establishes a contract |
|---|---|---|
| Contract | A recognized marker on a method, constructor, operator, local function, property or getter | Yes |
| Namesake | The class name looks right but its namespace or assembly is not recognized | No |
| Ambiguous | A configured name matches accessible types in more than one assembly | No |
| UnsupportedTarget | A recognized marker on a type, delegate, parameter, return value, event, setter or lambda | No |

`System.Diagnostics.Contracts.PureAttribute` needs no configuration. It must come from a framework assembly with the expected public key token. A `[method:]` or `[property:]` specifier is followed to the primary constructor or generated property it marks. A copy compiled into the project, or an unsigned assembly that reuses the framework's name, is a namesake.

## Configured markers

Each entry of `attributes` is `Namespace.Type` or `Namespace.Type, Assembly`. This extends the [proposed `purity.attributes`](../../../ROADMAP.md#method-purity-contracts-and-inference) with an optional assembly name. [cases.json](cases.json) stands in for the policy file, because the Product schema does not accept these keys.

A name without an assembly must match one assembly identity across the whole solution. Two projects that each see a different `MyCompany.Domain.PureAttribute` are both ambiguous, even though each compilation alone finds a single match. Adding the assembly name resolves it. Two assemblies with the same name and different keys stay ambiguous. A copy counts only in projects that can access it, so an internal copy inside a package is ignored. An internal copy compiled into one scanned project does count, and makes a name-only entry ambiguous for the whole solution.

A malformed entry, a type that does not exist and a class that is not an attribute each stop the run with exit code 2. Two members that share an id, such as file-local classes with the same name, do the same. So does source that does not compile, since an unbound `[Pure]` would otherwise look like a missing one.

## Results

Fourteen cases contain 65 labeled attributes. All standings match the labels written beside them, and no unlabeled line reports a declaration. The verifier also compares the member of each contract in the two largest cases with a handwritten list.

| Standing | Count |
|---|---:|
| Contract | 37 |
| Namesake | 15 |
| UnsupportedTarget | 7 |
| Ambiguous | 6 |

## Run

Use .NET SDK 10.0.1xx and Python 3.12.

```sh
dotnet build -c Release
python3 -B verify.py
```

Use `--write` only for an intentional change to the recorded declarations. The verifier still compares them with the labels first.

## Limits

- The fixtures are synthetic and compiled in memory. No MSBuild project or private solution was scanned.
- A marker on a class is reported and not applied to its members. The framework allows it there but does not say which members it covers.
- An override does not inherit the marker of its base method. An interface method keeps its own contract, which says nothing about its implementations.
- Only the reference pack's `System.Diagnostics.Contracts` was compiled against. The runtime, .NET Standard and .NET Framework identities are checked as a table.
- Two assemblies with the same name and key are treated as versions of one assembly. The evidence records each version.
- A nested marker class cannot be configured, and is a namesake when used. A public key token rules out an accidental copy. It does not stop a deliberate one, because public signing can reproduce it.
- Markers compiled into a DLL belong to POC-14T.
