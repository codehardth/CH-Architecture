# POC-14I · Tuple and pure BCL API recognition

[CoreAnalyzer](../../../src/CH.Purity/CoreAnalyzer.cs) recognizes tuple element reads through Roslyn's corresponding field. Write destinations, increments and writable arguments retain their own diagnostics. Returning an element by reference can expose writable storage, including through a conditional ref expression. These aliases require review. The analyzer visits receiver and argument operations separately, including nested clocks, virtual dispatch and ID creation.

Only an instance invocation of the platform Guid.ToString with no parameters and a string return qualifies. Formatted overloads and decimal formatting remain subject to review. [Fourteen controls](Cases.cs) include named, positional and nested elements. All matched under both policies. In the [private replay](../poc-14h/README.md), 18 tuple reads and two Guid calls no longer requested review. All original clock and ID findings remained visible.
