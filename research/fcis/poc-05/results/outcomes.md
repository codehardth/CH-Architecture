# POC-05 results

SDK 11.0.101. All 33 entry-point expectations matched. The intentionally unsafe sample returns a blocked verdict.

[Protocol](../README.md) · [Graph](graph.json) · [Call paths](traces.json) · [SARIF example](floating.sarif) · [Historical replay](replay.csv)

## Same compiled project graph, different source visibility

Opaque projects are reference-only for the scanner. Each column uses the exact same build.

| Entry | Core only | Core + Pricing + Rules | All four |
|---|---|---|---|
| fixed | review | pass | pass |
| floating | review | block | block |
| vendor-pure | review | review | pass |
| vendor-clock | review | review | block |

## Historical replay

72 marked POC-01 cases, with four unmarked controls shown separately in the CSV. File-level results on .NET 11 agreed with the archived CH decisions after mapping silent to pass.

| Group | File only B/R/P | Graph, Support opaque B/R/P | Graph, Support source B/R/P |
|---|---|---|---|
| effect | 28 / 5 / 0 | 28 / 5 / 0 | 29 / 4 / 0 |
| pure | 3 / 8 / 16 | 3 / 8 / 16 | 3 / 7 / 17 |
| opaque | 2 / 6 / 1 | 2 / 7 / 0 | 2 / 7 / 0 |
| policy | 3 / 0 / 0 | 3 / 0 / 0 | 3 / 0 / 0 |

B/R/P means block, review and pass. A pass is silence within the scanned scope.

## Entry decisions

Direct counts only the original diagnostics located in the entry itself. Graph adds reachable bodies and explicit uncertainty checks. The last column shows the shortest witness for the highest-severity finding. See traces.json for all terminals.

| Entry | Direct | Graph | First witness |
|---|---|---|---|
| local | pass | pass | — |
| direct | block | block | `Core.Orders.Clock → Restricted API: System.DateTime.UtcNow` |
| nested | pass | block | `Core.Orders.Nested → Core.Orders.First → Core.Orders.Last → Restricted API: System.DateTime.Now` |
| fixed | review | pass | — |
| floating | review | block | `Core.Orders.Floating → Pricing.Price.Floating → Rules.Tax.Rate → Restricted API: System.DateTime.UtcNow` |
| edit | review | block | `Core.Orders.Edit → Pricing.Price.Adjust → Rules.Tax.Edit → Non-local write (strict policy): input[0]` |
| getter | review | block | `Core.Orders.Property → Pricing.Price.get_Rate → Rules.Tax.Rate → Restricted API: System.DateTime.UtcNow` |
| extension | review | block | `Core.Orders.Extension → Pricing.Price.WithFee → Rules.Tax.Rate → Restricted API: System.DateTime.UtcNow` |
| file | review | block | `Core.Orders.ReadFile → Pricing.Price.ReadFee → Rules.Tax.Read → Restricted API: System.IO.File.ReadAllText(string)` |
| generic | review | block | `Core.Orders.Generic → Pricing.Price.Through → Rules.Tax.ViaGeneric → Rules.Tax.Rate → Restricted API: System.DateTime.UtcNow` |
| pure-overload | review | pass | — |
| impure-overload | review | block | `Core.Orders.ImpureOverload → Pricing.Price.Select → Rules.Tax.Overload → Rules.Tax.Rate → Restricted API: System.DateTime.UtcNow` |
| initializer | review | block | `Core.Orders.Initializer → Pricing.Snapshot.#ctor → Pricing.Snapshot/instance-init → Rules.Tax.Rate → Restricted API: System.DateTime.UtcNow` |
| static-initializer | review | block | `Core.Orders.StaticInit → Pricing.Cached.Get → Pricing.Cached/static-init → Rules.Tax.Rate → Restricted API: System.DateTime.UtcNow` |
| constructor | review | block | `Core.Orders.Constructor → Pricing.Manual.#ctor → Restricted API: System.Console.WriteLine(string?)` |
| conversion | review | block | `Core.Orders.ConvertUnit → Pricing.Unit.op_Implicit → Rules.Tax.Token → Restricted API: System.Environment.TickCount` |
| operator | review | block | `Core.Orders.Add → Pricing.Unit.op_Addition → Rules.Tax.Rate → Restricted API: System.DateTime.UtcNow` |
| auto | review | pass | — |
| interface | review | review | `Core.Orders.Contract → Runtime dispatch: Shop.Core.IQuote.Read()` |
| polymorphic | review | review | `Core.Orders.Polymorphic → Runtime dispatch: Shop.Core.Strategy.Eval()` |
| delegate | review | review | `Core.Orders.Callback → Runtime dispatch: System.Func<int>.Invoke()` |
| dynamic | review | review | `Core.Orders.Late → Indirect or asynchronous operation: DynamicInvocation` |
| vendor-pure | review | review | `Core.Orders.VendorQuote → Outside analyzed source: Shop.Vendor.Provider.Quote(int)` |
| vendor-clock | review | review | `Core.Orders.VendorClock → Outside analyzed source: Shop.Vendor.Provider.Refresh()` |
| deferred | pass | review | `Core.Orders.Deferred → Deferred enumeration: System.Collections.Generic.IEnumerable<int>` |
| array | pass | pass | — |
| pure-recursion | pass | pass | — |
| mutual-recursion | pass | block | `Core.Orders.Cycle → Core.Orders.Back → Core.Orders.Last → Restricted API: System.DateTime.Now` |
| diamond | pass | block | `Core.Orders.Diamond → Core.Orders.Last → Restricted API: System.DateTime.Now` |
| mixed | review | block | `Core.Orders.Mixed → Core.Orders.First → Core.Orders.Last → Restricted API: System.DateTime.Now` |
| local-function | pass | block | `Core.Orders.LocalFunction → Core.Orders.LocalFunction/Get@2375 → Core.Orders.Last → Restricted API: System.DateTime.Now` |
| unused-local | pass | pass | — |
| independent | pass | pass | — |

## Other checks

- Traversal depth and node limits each produced review. An absent entry point or undeclared project failed the check.
- POC-04 Orders.Decide was scanned separately with the same engine. Its C# 15 union and data-only effects produced no finding in the checked scope.
