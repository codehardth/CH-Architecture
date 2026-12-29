# POC-DDD06C · Inheritance and generic resolution

[Resolver](Resolution.cs) · [Three-project fixture](fixtures/) · [Executable checks](../poc-ddd01/phase1.py)

Resolve each qualified name at its metadata arity across source assemblies, then compare Roslyn original definitions with symbol equality. Traverse the base chain and all inherited interfaces. A name without angle brackets selects a non-generic definition. Use `<>` for one parameter and `<,>` for two.

Ticket inherits through the abstract Middle class in Contracts. Its evidence contains the configured generic root and indirect custom interface. Abstract intermediates, unrelated types and two-parameter definitions do not match the single-parameter declaration. The two-parameter positive control succeeds only with the matching arity. Identically named markers in different projects require a unique assembly selection.

The verifier inserts a fourth project between Models and Contracts and changes the Contracts assembly name to Domain.Core. The transitive match must use the new assembly name. Duplicate assembly names fail before discovery.

Scope is limited to simple source project references and top-level marker definitions in the supplied graph. NuGet and generated declarations require a separate evaluated graph adapter. The project paths are source inputs only. The tool never runs their build tasks.
