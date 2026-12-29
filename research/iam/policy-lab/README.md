# Phase 3 · IAM policy experiments

[Client configuration](../poc-iam08/README.md) → [Runtime validation](../poc-iam10/README.md) → [ABAC](../poc-iam11/README.md) → [Provider equivalence](../poc-iam12/README.md)

The four studies share a test harness. Each study keeps its decision logic and results in its own directory. [Policy.Core](Core/Policy.Core.csproj) runs the CH.Purity analyzer on the four decision files. [Program.cs](Program.cs) collects the HTTP observations, checks explicit expectations and renders the reports.

## Reproduce

Run from the repository root with the .NET SDK in [global.json](global.json), Python 3.12, JDK 21 and curl on Linux.

```bash
cd research/iam/policy-lab
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run -c Release --no-build -- --check
python3 live.py
```

* `--check` replays saved registrations and receipts and compares regenerated reports with the committed files. It makes no issuer requests and cannot prove that a saved receipt came from an authentic token.
* Every mode also runs [the controls](Controls.cs), which test the decision rules directly and send locally signed tokens to the API.
* `python3 live.py` exercises temporary Keycloak and OpenIddict instances and a loopback ASP.NET Core API with fresh tokens. It checks the live results against the committed evidence. The [IAM03 launcher](../poc-iam03/live.py) verifies the pinned distribution before extraction. This suite allows up to nine minutes for initial database setup on slow hosts. To reuse an archive, add `--archive /absolute/path/to/keycloak-26.8.4.tar.gz`.
* `dotnet run -c Release --no-build -- --openiddict` runs the 21 approval probes with OpenIddict independently.
* `python3 live.py --write` regenerates the result files. Review the diff and repeat both verification commands after changing a fixture.

## Scope

All clients, users, invoices and environment signals are synthetic. HTTP is restricted to disposable loopback fixtures. The identity servers issue signed access tokens. The API checks them using a snapshot of each issuer's public keys. The browser driver handles the Keycloak form over HTTP and captures the callback without visiting the external URL. It does not run browser JavaScript.

The launcher passes credentials and tokens only within the temporary fixture and local processes. Reports contain selected registration fields and decision evidence. Negative controls intentionally include an underprotected route and a wider grant. Do not deploy this harness as application middleware.
