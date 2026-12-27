# ADR-CORE01-001 · Language for the next policy core

**Status** Accepted for the CORE02 and CORE03 experiments, 2026-12-27. Revisit before CLI distribution.

## Decision

Use C# on .NET 11 for the typed architecture specification and pure decision engine in CORE02–03. Keep the existing Python gate operational and Python as the independent test and measurement harness. Leave TypeScript analysis with its existing compiler integration. Treat this comparison's two short implementations as fixtures. Maintain one authoritative policy implementation when the product ships.

## Context and evidence

We need a decision that preserves four outcomes, lets the framework detect mistakes in its own code and keeps adoption costs visible. We gave correctness veto power. Among candidates that pass, we prioritize verifiable Core boundaries over throughput for a synthetic batch.

Both programs matched the [same 16,492 answers](results/correctness.json), including every combination of seven check statuses. The [measurements](results/benchmark.json) favor Python for a fresh CLI (31.73 vs 42.87 ms median) and for replaying 26 scenarios. C# took 60.71 vs 89.93 ms for the full warm suite, with similar p95 and more than twice the peak RSS. The workload includes JSON and pipes. It cannot predict full repository scan time.

The deciding evidence was [the self-check](selfcheck.py). The existing CH.Purity analyzer ran during the C# Core build and rejected both a clock read and opaque dispatch. We also encountered a conservative review of array length. We can apply this check to the next typed model as it grows. The Python prototype has no equivalent CH check in this experiment.

## Alternatives and consequences

- Keeping the whole gate in Python minimizes packaging and startup cost in this test. It remains a viable fallback if cold runs dominate. Checking its own Python policy would require another analyzer or a different assurance strategy.
- Moving every adapter and research script to C# would expand migration cost beyond what this test validates. Keep the plugin boundary explicit in CORE04.
- The C# path adds an SDK build, a runtime prerequisite and extra project files. Keep IO in the CLI, exercise missing or unknown variants at the boundary and surface review diagnostics in CI. A passing analyzer does not establish mathematical purity.

## Revisit

Run the same fixtures against the typed engine, then measure end-to-end CLI startup, memory and installation on representative repositories before CORE05 ships. Reopen this decision if gate parity breaks, supported environments cannot run the tool, measured CI cost exceeds the project's budget, or self-checks require broad exceptions. Retain POC-13 as the fallback until those checks pass. CORE06 must cover project boundaries, analyzer loading and tampering as well as the first purity check.
