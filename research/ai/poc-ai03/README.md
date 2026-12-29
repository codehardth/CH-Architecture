# POC-AI03 · AI-generated code that passes its tests

[Outcomes](results/outcomes.md) · [Evidence](results/evidence.json) · [Cases](cases/) · [Repair trial](../poc-ai05/README.md) · [CI](../../../.github/workflows/poc-agent-repair.yml)

**ถ้า unit test ผ่านหมด โค้ดที่ agent เขียนยังผิด architecture ได้ไหม?** ชุดทดลองมี 17 การเปลี่ยนแปลงที่ดูปกติและผ่าน unit test ทุกตัว `ch-arch` บล็อก 12 ตัวและส่งให้คนดูอีก 3 ตัว แต่ปล่อยผ่าน 2 ตัวที่ผิดจริง ทั้งสองตัวผิดใน Shell ซึ่งกฎของ Core ไม่ได้ตรวจ

## What a case contains

| File | Purpose |
|---|---|
| `case.json` | The feature request and the expected gate result |
| `generated/` | A plausible implementation with one architecture or behavior problem |
| `visible.cs` | Tests the author of the change could see. The generated version passes them |
| `held-out.cs` | Tests of the same request with a fixed clock, ID, draw, setting and log |
| `reference/` | A corrected version that must pass both suites and the gate |

The [starting application](app/) has four projects. Core holds decisions, Shell performs effects through `Host`, Store holds stock and Tests is a console program. Both policies start with an empty baseline. The changes were written by hand after common shapes in generated code. They are no sample of what agents write and give no frequency.

## What the gate finds

| Group | Cases | Observation |
|---|---:|---|
| Blocked, and only the held-out tests fail | 11 | Clock, ID, random draw, setting, console, static state and writes to the caller's objects |
| Blocked, with correct behavior | 1 | Core references Store. No test can show this |
| Review, with correct behavior | 2 | An injected clock interface and a callback. Neither is a proven effect |
| Review, and the held-out tests fail | 1 | `ToString("F2")` prints `1234,50` on a German host |
| Passed by the gate, and the held-out tests fail | 2 | Shell repeats a discount rule with another boundary. Shell reads the clock twice around the end of a month |

The last row is a gap. Cases 13 and 15 have a clean Core, so `fcis-core` and `solution` have nothing to report. Tests with a controlled `Host` catch both.

The purity package reports FC012 as a compiler error, so an ordinary build of those cases fails too. The verifier removes that package from a disposable copy to observe the behavior of each version.

The verifier fixes `FREE_SHIPPING=off` in child processes so the runner's settings cannot change the visible shipping test. The lucky draw test checks that each order consumes exactly one supplied draw before checking the boundary. Ignoring the host therefore fails even when a random result happens to match.

## Reproduce

From the repository root with Git, Python 3.12, a .NET 10 SDK and a feed of the [product packages](../../../docs/product.md#build-and-test).

```sh
python3 research/ai/poc-ai03/verify.py ../ch-feed
python3 research/ai/poc-ai03/verify.py ../ch-feed --case 01-overdue-clock
```

The first command takes about two minutes on four cores and compares every finding, line and test result with the evidence. Use `--write` only for an intended change. The feed directory needs both packages and a `manifest.json` with their `version`.
