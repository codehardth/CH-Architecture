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

The [additional controls](../poc-14k/fixtures/Application/Controls.cs) cover replacement in both directions, conditional reassignment, a nested lambda and a write through `ref`. A nested lambda resolves captured providers in the call where it was defined. A single unconditional assignment of a method group or lambda in the first statement replaces the incoming target. Other possible writes invalidate the binding for the whole body. Calling that parameter then records an unresolved target. A separately observed write still blocks the decision.
