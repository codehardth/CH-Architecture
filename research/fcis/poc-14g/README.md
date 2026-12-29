# POC-14G · Temporal dependencies and time zones

[Calendar](Calendar.cs) · [Replay checks](verify.py) · [SQLite adapter](store.py) · [Synthetic evidence](results/evidence.json)

## Run Phase 4

From this directory on Linux with tzdata, .NET SDK 10.0.1xx and Python 3.12, run

```sh
dotnet restore --locked-mode
python3 -B verify.py
```

The runner builds the Release executable from the restored project before compiling the intentionally invalid consumer separately. Only one distinct error site in `InvalidUse.cs` may report `VOG009`. The runner starts a new process for each host zone and verifies its actual zone ID. It uses a scripted clock, fixed invoice and command IDs, and temporary databases. Use `--write` only to refresh synthetic evidence after the assertions pass. The [14O solution replay](../poc-14o/README.md) runs separately on a private checkout.

## March UTC interval

The contract is the half-open interval from March 1 to April 1, 2026 in UTC. [Calendar.cs](Calendar.cs) checks one .NET tick (100 ns) before, at and after each endpoint. Python checks the exact timestamps, six inclusion decisions and the independently derived UTC and Bangkok dates.

| Host TZ | Explicit instant, start | Explicit instant, end | Host wall time interpreted as UTC |
|---|---|---|---|
| UTC | out, in, in | in, out, out | 0 mismatches |
| Asia/Bangkok | out, in, in | in, out, out | 2 mismatches, just before each edge |

The same instant may legitimately have two different dates. For example, March 31 at 17:00 UTC is already April 1 for Billing. Check whether the caller needs a UTC instant, a UTC date or a business date before recommending a change.

## Shared Billing fixture

The executable supplies calendar and identity inputs. [Billing.Core](Core/Billing.Core.csproj) contains the pure lifecycle and amount decisions and builds with CH.Purity. Python submits commands, persists decisions, reloads rows and compares observations with explicit expectations.

| Experiment | What the control demonstrates |
|---|---|
| [14Q](../poc-14q/README.md) | A second clock read can change the month even with a fixed command ID. |
| [DDD08](../../ddd/poc-ddd08/README.md) | Reload retains identity. An interrupted save can leave no committed change. |
| [DDD09](../../ddd/poc-ddd09/README.md) | Handwritten and generated IDs agree. A shallow wrapper allows a nested mutation. |
| [DDD13](../../ddd/poc-ddd13/README.md) | A writer outside the aggregate can persist invalid amounts. |

These are executable synthetic controls. Production rules, new analyzer diagnostics and automatic fixes require separate review.
