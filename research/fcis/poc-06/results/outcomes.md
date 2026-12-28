# POC-06 · Alias and escape analysis

[Method](../README.md) · [Evidence](evidence.json) · [CSV](matrix.csv)

All 48 candidate expectations matched. 15 historical strict decisions matched POC-05. These are fixture checks, not a production accuracy estimate.

| Run | Block | Review | Pass |
|---|---:|---:|---:|
| strict | 30 | 15 | 3 |
| candidate | 26 | 10 | 12 |

## POC-01 subset, including one unmarked control

| Case | Strict | Candidate | Evidence |
|---|---|---|---|
| LocalArray | block | pass | F · array write · allocation:1@208 |
| LocalList | review | pass | F · List<int>.Add · allocation:1@207 |
| ReadArray | pass | pass | No unresolved write or escape |
| Array | block | block | F · array write · input:a |
| AliasWrite | block | block | F · array write · input:a |
| Ref | block | block | F · write via ref/out · input:x |
| InputSetter | block | block | F · property write · input:b |
| SharedList | review | block | F · List<int>.Add · static:Data |
| MutateList | review | block | F · List<int>.Add · input:xs |
| IndirectList | review | block | F -> Mutate · List<int>.Clear · input:a |
| UnmarkedLocalArray | block | pass | F · array write · allocation:1@193 |
| Memory | block | block | Restricted API: System.IO.MemoryStream.MemoryStream() |
| LocalSeed | block | block | Restricted API: System.Random.Next() |
| Culture | review | review | F · unmodeled call · unresolved |
| Clock | block | block | Restricted API: System.DateTime.UtcNow |

## New probes

| Case | Strict | Candidate | Evidence |
|---|---|---|---|
| AliasChain | block | block | F · array write · input:a |
| BothContexts | review | block | F -> Push · List<int>.Add · input:x |
| BothExternal | block | block | F · array write · input:x\|input:y |
| BothLocal | block | pass | F · array write · allocation:3@130 |
| BranchAssignment | pass | review | F · branch-dependent rebinding · unresolved |
| CallbackAndWrite | review | block | F · List<int>.Clear · input:a |
| CrossTwoHelpers | review | block | F -> First -> Second · List<int>.Clear · input:x |
| CyclicReturn | block | review | F · returned mutable object · allocation:1@127 |
| FreshAlias | block | pass | F · array write · allocation:1@125 |
| FreshFactory | block | pass | F · array write · allocation:1@178 |
| HiddenGetter | block | block | Restricted API: System.Environment.TickCount |
| IgnoreOtherEffects | block | block | Restricted API: System.DateTime.UtcNow |
| InputHelper | review | block | F -> Push · List<int>.Add · input:x |
| LocalHelper | review | pass | F -> Push · List<int>.Add · allocation:1@126 |
| MayAlias | block | review | F · ambiguous branch · unresolved |
| NestedInput | review | block | F · List<int>.Add · input:b.Values |
| NestedLocal | block | pass | F · field write · allocation:1@126 |
| OldAlias | block | block | F · array write · input:a |
| OldFreshAlias | block | pass | F · array write · allocation:1@135 |
| PassThrough | block | block | F · array write · input:x |
| PublishNested | block | block | F · field write · input:b |
| ReadOnlyList | review | pass | No unresolved write or escape |
| RebindFresh | block | pass | F · array write · allocation:1@138 |
| RebindInput | block | block | F · array write · input:a |
| ReceiverBeforeValue | block | block | F · array write · input:a |
| RecursiveHelper | pass | review | F · recursive or exhausted call budget · unresolved |
| RetainOpaque | review | review | F · passed to opaque call · allocation:1@150 |
| ReturnAlias | block | review | F · returned mutable object · allocation:1@128 |
| ReturnNested | block | review | F · returned mutable object · allocation:1@127 |
| SharedArray | block | block | F · array write · static:Data |
| UnknownCollection | review | review | F · unmodeled call · unresolved |
| UnsupportedLoop | review | review | F · unsupported Loop · unresolved |
| WrappedInput | block | block | F · List<int>.Clear · input:input |
