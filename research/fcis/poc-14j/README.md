# POC-14J · Collection ownership and escape analysis

[ListOwnership](../../../src/CH.Purity/ListOwnership.cs) follows local declarations back to the original concrete List allocation and checks all aliases across the enclosing operation tree. It allows local mutation only when every observed use is accepted. A snapshot via ToArray copies the container. Returning a reference or live view, passing the list, a capture, by-ref alias, reassignment or unknown origin keeps the mutation in review. Local alias chains longer than 32 also need review.

Direct parameter, static and instance field mutations block. The analyzer follows null-conditional calls and identity casts to the receiver. If the parameter holding a field can be reassigned, its origin needs review. Pragmatic's existing scalar self-write exception never extends to referenced collections. Equality and callbacks are independent risks. A confirmed write can also carry a warning. Parameterless and capacity constructors have no enumeration effect. Enumerable constructors, runtime interface calls and custom comparisons remain subject to review.

[26 controls](Cases.cs) include both profiles. Four POC-01 observations changed in the [regression suite](../../../src/CH.Purity.Tests/verdicts.csv). LocalList passes. SharedList, MutateList and IndirectList block. [Benchmark and limitations](../poc-14h/README.md).

This proof is intraprocedural, flow-insensitive and restricted to selected concrete List operations. It does not infer whether an arbitrary helper returns a fresh collection. The analyzer checks element expressions separately. Deep ownership of elements and aggregate lifecycle are outside this experiment.
