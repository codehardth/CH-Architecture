# Follow one stock update through Preview 2

[Install the CLI](getting-started.md) · [คำอธิบายภาษาไทย](use-cases.md#stock) · [DDD decisions](ddd-guide.md)

Run this exercise in an empty folder with .NET 10, Bash and the matching Preview 2 packages available for restore. The sample has a domain method that updates two properties and reads a clock. We want to review state changes without overlooking the clock.

## Create the project

```bash
dotnet new classlib -n Shop.Domain -f net10.0 --no-restore
cat > Shop.Domain/Stock.cs <<'CS'
namespace Shop.Domain;

public interface IAggregateRoot { }

public abstract class Audited
{
    public System.DateTime UpdatedAt { get; protected set; }
}

public sealed class Stock : Audited, IAggregateRoot
{
    public int Id { get; }
    public int Quantity { get; private set; }
    public void Receive(int units)
    {
        Quantity += units;
        UpdatedAt = System.DateTime.UtcNow;
    }
}
CS
p=Shop.Domain/Shop.Domain.csproj
ch-arch discover --project "$p" --format json > before.json
```

Find `Shop.Domain.Stock` in `entities`. Expect `EntityCandidate`, score 6 and root status `Candidate`. The marker, identity and transition contribute 3, 2 and 1. The report also notes missing repository evidence. An exit of 0 here tells you discovery completed.

## Compare the policies

```bash
ch-arch init --template fcis --project "$p"
ch-arch validate
ch-arch adopt --project "$p" --entity Shop.Domain.Stock --format json > impact.json
```

Expect exit **1** from `adopt`. Read `impact.current` and `impact.proposed`. Both policies block the method with `unresolved: review` because the clock read remains.

| Operation | Strict | Proposed Pragmatic |
|---|---|---|
| Update Quantity on this instance | FC012 | FC012M |
| Set the inherited UpdatedAt property | FC012 | FC012M |
| Read System.DateTime.UtcNow on the same line | FC012 | FC012 |
| Blocking / review | 3 / 0 | 1 / 2 |

## Verify the decision

```bash
ch-arch discover --project "$p" --entity Shop.Domain.Stock --format json > proposal.json
```

Read `proposal.diff` and `proposal.after`. To keep Strict, stop here. To accept the two state changes for review in this exercise, replace `REVIEWED_DIGEST` with `proposal.approval` from the inspected report. This writes the policy.

```bash
ch-arch discover --project "$p" --entity Shop.Domain.Stock --approve REVIEWED_DIGEST
ch-arch check --format json > check.json
```

Expect exit **1** and the proposed counts. To remove the clock finding, change the signature to `Receive(int units, System.DateTime nowUtc)` and assign `UpdatedAt = nowUtc;`. Pass a UTC instant from the caller. Run `ch-arch check` again. Expect two FC012M warnings and exit **3** under the default review setting. Test the quantity and timestamp with a fixed instant before accepting the remaining warnings.

For a PR, commit the policy and the sample first, then compare later commits with [gate](ci-cd.md#pull-request-gate). To compare uncommitted work, use a [reviewed baseline](baseline.md).
