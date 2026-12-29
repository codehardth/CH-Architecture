# POC-14L · Delegates and hidden effects

[Binder](Callbacks.cs) · [Source fixture](../poc-14k/fixtures/Application/Handler.cs) · [Run](../poc-14k/README.md#run-all-six-experiments)

All providers reach the same `Func<Guid>` invocation through Provide, Forward and Decide. Each call creates a fresh binding by parameter ordinal. The trace records the delegate invocation and the source argument. An uninvoked lambda body contributes no effect.

| Provider | Decision | Reason |
|---|---|---|
| Fixed | Pass | Returns Guid.Empty |
| Generated | Block | Method group binds Guid.NewGuid |
| Wrapped | Block | Lambda calls Guid.NewGuid |
| Captured | Block | Callback increments an enclosing local |
| ReadCaptured | Review | Read of an enclosing value with no stability proof |
| Unknown | Review | No target supplied at the entry |

All six decisions matched the independent expectations. Direct method groups, inline lambdas and forwarded parameters are supported. Delegate fields, arbitrary aliasing, multicast invocation and unresolved runtime implementations require further analysis. Capturing a value alone cannot establish an external write.
