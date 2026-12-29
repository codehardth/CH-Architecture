# POC-14S · Pure contract verification

[Assessment](Core/Assessment.cs) · [Call walk](Evidence.cs) · [Inert references](Inert.cs) · [Labeled cases](fixtures/Core/Plan.cs) · [Recorded evidence](results/evidence.json) · [Policy comparison](policy.py) · [Plan](../../../ROADMAP.md#method-purity-contracts-and-inference)

Does a method marked `[Pure]` keep its promise? [POC-14R](../poc-14r/README.md) supplies the declarations. This probe joins each one with two independent sources:

1. **Policy trace.** The existing [CH.Purity analyzer and call index](../../../src/CH.Purity/CallIndex.cs) list every `FC012` and `FC012U` that the method can reach. The probe never removes or adds one.
2. **Call walk.** It follows the operations that run when the method runs, across projects, helpers and delegates. It confirms an `FC012` only at an operation that executes. Like [POC-14L](../poc-14l/README.md), it binds a delegate to one particular call.

| Verdict | Condition |
|---|---|
| Violation | The walk reached a forbidden operation or a write that the caller can observe. The report starts at the marker and lists each call with its source location. The shortest path comes first. |
| Unverified | Nothing was confirmed, and at least one policy finding remains open. A missing body also ends here. |
| Verified | Nothing was confirmed, and every policy finding is absent or set aside with a recorded reason. |

A finding is set aside in two situations. The reference can never run, as in `nameof(DateTime.UtcNow)` or a method group in a local that nobody reads. Or the walk followed the complete call and knew the target at every visit to a delegate. The policy diagnostic stays in the report either way.

## Results

All 70 labeled contracts match: 15 verified, 32 violations and 23 unverified.

| Roadmap case | Verdict | First violation |
|---|---|---|
| Marked calculation | Verified | |
| `Guid.NewGuid()` | Violation | The call itself |
| Helper that reads `DateTime.UtcNow` | Violation | Marker, helper call, clock read |
| Write to a caller's list | Violation | The `Add` call |
| Delegate supplied by the caller | Unverified, `FC012U` kept | |
| `nameof`, uncalled method group, unevaluated expression | Verified, `FC012` kept | |
| Direct clock read, known ID delegate that is called | Violation | The read, or the delegate call and its method group |

The marker decides nothing. A `[Pure]` method in a DLL without source stays `FC012U`, so its caller is unverified. That is the `trustExternalAttributes: false` behavior in the plan.

**Same policy result with and without the marker.** [policy.py](policy.py) uses the packaged CLI and analyzer. It inserts `[System.Diagnostics.Contracts.Pure]` before 38 methods in the public [14I](../poc-14i/Cases.cs) and [14J](../poc-14j/Cases.cs) controls. After mapping columns back, all 40 findings, their baseline identities and the gate decision stay the same under `unresolved: review` and `unresolved: block`. Four isolated Core fixtures produce exactly the decisions in the [roadmap table](../../../ROADMAP.md#method-purity-contracts-and-inference) for `check` and `gate`.

## Run

Use .NET SDK 10.0.1xx and Python 3.12.

```sh
dotnet build -c Release
python3 -B verify.py
```

`policy.py FEED 10` needs a folder with the two product packages, for example from `python3 eng/release.py pack dist` at the repository root. The [workflow](../../../.github/workflows/poc-pure-contracts.yml) builds them.

## What an unverified result can hide

An unverified method can still be impure. The walk leaves these cases open rather than guess:

- Code in an iterator or a lazy query, such as a lambda in `Select`. It runs when somebody enumerates the result.
- Static and instance initializers, overridable calls, delegates in fields, delegates that capture variables and compiler-generated calls such as `Dispose`.
- A write to an object that the method created itself. Strict policy reports `FC012`, but the caller cannot see the change. The probe keeps the finding and does not call it a violation.
- Statements the compiler proves unreachable, and calls to a `[Conditional]` method whose symbol is not defined.

A violation covers every operation that Strict forbids when it executes, including `System.Threading` and `System.Reflection` members that may be harmless in context. A conditional path counts, because some input reaches it. The receiver of an instance method is an input, so reading its state is allowed.

The private 14H sample with its 682 protected findings was not replayed here. All fixtures are synthetic, so there is no estimate of false positives or missed violations on real code. Overall accuracy, unmarked methods (14U) and markers across DLL builds (14T) remain open. Nothing in the Product changes.
