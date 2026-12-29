# POC-14F · Inherited storage and mutation preview

[Storage reader](Storage.cs) · [Pure decision](Preview.cs) · [Real replay](../poc-14e/results/replay.json) · [Tests](../../ddd/poc-ddd01/phase1.py)

The research CLI records the current method's type, declaring type, member, source position and reason for each supported member write. Only a direct field or non-virtual auto-property with source evidence on the current instance can be proposed for review. The receiver's concrete type must be explicitly named under Pragmatic. A base-class approval, discovered marker or high entity score gives no permission. Strict is the default.

Thirteen labeled sites include inherited fields and properties, virtual and custom setters, a nested object, another instance, an alias, a ref property, static state, captured and local functions and a clock read on the same line. In the approved case four writes qualify for review. Separate C# 14 controls check that increment and compound assignment through an inherited custom getter remain FC012 even when the compiler supplies the backing field and setter. A plain inherited auto-property remains eligible. A separate clock finding remains a block. This prototype covers member writes in methods and accessors. It skips constructors and new-object initialization. It does not prove ownership of arbitrary references or collections.

## Verify locally against POC-14H

Run [the build and controls](../poc-14e/README.md#reproduce) first. Use the clean uninstrumented source directory, reference policies and completed current 14H replay directory. The adapter verifies the source against the pinned instrumented copy by reproducing only the original analyzer reference insertion in memory. It checks the complete input inventory and the 682 protected findings against the pinned reference reports, including severity and message. It joins writes by physical file, line and column. Both installed and additional reviews require a matching approval and direct storage. An installed review must also match the reported self type. The comparison prints only totals.

```sh
python3 research/fcis/poc-14f/compare.py "$CLEAN_DOMAIN" "$REFERENCE" "$PRIVATE/current"
```

| Policy | Installed errors → preview | Installed entity reviews → preview | Additional inherited writes for review |
|---|---:|---:|---:|
| Strict | 713 → 713 | 0 → 0 | 0 |
| Pragmatic 26 | 300 → 290 | 413 → 423 | 10 |
| Pragmatic 27 | 252 → 242 | 461 → 471 | 10 |

All 566 member-write sites matched in each profile. Both Pragmatic lists identified the same ten additional inherited auto-property writes. No existing review disappeared. Other effects, including the 31 external collection blocks, remain separate. The installed policy stays unchanged. Product adoption requires a separate decision and packaged tests.
