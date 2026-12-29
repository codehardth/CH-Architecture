# POC-14S · Pure contract verification

[Assessment](Core/Assessment.cs) · [Call walk](Evidence.cs) · [Inert references](Inert.cs) · [Labeled cases](fixtures/Core/Plan.cs) · [Recorded evidence](results/evidence.json) · [Policy comparison](policy.py) · [Plan](../../../ROADMAP.md#method-purity-contracts-and-inference)

Does a method marked `[Pure]` keep its promise? [POC-14R](../poc-14r/README.md) supplies the declarations. This probe joins each one with two independent sources:

1. **Policy trace.** The existing [CH.Purity analyzer and call index](../../../src/CH.Purity/CallIndex.cs) list every `FC012` and `FC012U` that the method can reach. The probe never removes or adds one.
2. **Call walk.** It follows the operations that run when the method runs, across projects, helpers and delegates. It confirms an `FC012` only at an operation that executes. Like [POC-14L](../poc-14l/README.md), it binds a delegate to one particular call.

| Verdict | Condition |
|---|---|
| Violation | The walk reached a forbidden operation or a write that the caller can observe. The report starts at the marker and lists each call with its source location. The shortest path comes first. |
| Unverified | Nothing was confirmed, and a policy finding remains open or some code was not followed. A missing body also ends here. |
| Verified | Nothing was confirmed, the walk followed all code it reached, and every policy finding is absent or set aside with a recorded reason. |

A constructor without `: base()` still runs a base constructor. The analyzer judges that call at the constructor name, and the walk follows it into source.

A finding is set aside in two situations. The reference can never run, as in `nameof(DateTime.UtcNow)` or a method group in a local that nobody reads. Or the walk followed the complete call and knew the target at every visit to a delegate. The policy diagnostic stays in the report either way.

**Silence is not proof.** The policy trace has blind spots, such as static automatic properties, `new T()`, `dynamic` values, tuple conversions and the `Add` calls behind a collection expression. The walk accepts a fixed list of operations. Anything else becomes a gap with a location, and one gap withholds Verified. A `#pragma` or `[SuppressMessage]` that hides `FC012` does not hide the effect.

## Results

All 147 labeled contracts match: 28 verified, 45 violations and 74 unverified. Each label names the open findings, the ones set aside, the first effect and every call before it. Many fixtures come from an independent review that looked for wrong verdicts.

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
- Initializers that do more than hold plain values, static constructors, overridable calls, delegates in fields, delegates that capture variables and compiler-generated calls such as `Dispose`.
- A write to an object that the method created itself, or to a copy of a struct. Strict policy reports `FC012`, but the caller cannot see the change. The probe keeps the finding and does not call it a violation.
- Operands and statements that a constant rules out, and calls to a `[Conditional]` method whose symbol is not defined.

A violation covers every operation that Strict forbids when it executes, including `System.Threading` and `System.Reflection` members that may be harmless in context. A conditional path counts, because some input reaches it. The receiver of an instance method is an input, so reading its state is allowed. Elements of a mutable argument are inputs too. Verified does not cover exceptions, termination or a second thread that changes an argument during the call.

The private 14H sample with its 682 protected findings was not replayed here. All fixtures are synthetic, so there is no estimate of false positives or missed violations on real code. A source file nested more than 1,000 levels deep stops the run with exit code 2, because the shared call index is recursive. Depth that adds up across calls becomes a gap. Overall accuracy, unmarked methods (14U) and markers across DLL builds (14T) remain open. Nothing in the Product changes.
