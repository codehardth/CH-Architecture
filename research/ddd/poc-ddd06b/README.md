# POC-DDD06B · Configurable aggregate roots

[Reader](Settings.cs) · [Example with unresolved cases](fixtures/architecture.yaml) · [Symbol resolution](../poc-ddd06c/README.md)

The experimental **Discovery** executable reads the source root's architecture.yaml when present. Use an external file to keep research settings separate from a Product policy. The installed ch-arch CLI does not accept the ddd keys. The executable never writes a policy.

```yaml
ddd:
  aggregateRoots:
    interfaces:
      - Domain.ICustom
      - type: Domain.IShared
        assembly: Contracts
    baseClasses:
      - Domain.CustomRoot
      - Domain.AggregateRoot<>
```

After [building](../../fcis/poc-14e/README.md#reproduce), run from research/ddd/poc-ddd01.

```sh
dotnet bin/Release/net10.0/Discovery.dll ../poc-ddd06c/fixtures --policy ../poc-ddd06b/fixtures/architecture.yaml
```

Both lists are optional. Each mapping needs a qualified type and simple assembly name. Unknown marker keys, duplicate entries, aliases, malformed names and closed generics fail with exit 2. An unresolved name produces a missing or ambiguous entry with the policy line and matching symbols. Only one resolved symbol can declare a root. The report preserves lifecycle and convention evidence. Neither configuration nor discovery grants a purity exception.

The supplied fixture resolves four marker entries, reports one missing marker and returns two matches for one ambiguous interface. Six classes are declared, including types without Id. Selecting the Other assembly adds only Shadow. An unrelated same-short-name interface stays unmatched. The verifier also checks that removing the policy restores the original result.
