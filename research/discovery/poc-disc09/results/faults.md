# POC-DISC09 · The same mistake in both engines

[Experiment](../README.md) · [Agreement](agreement.md) · [Script](../faults.py)

Each row makes one change. The effect column runs the changed engine on the 4080 agreed cases. The strict column adds an input schema exported from the C# types and removes built-ins such as the clock.

| Mistake | C# build | Effect in C# | `opa check` | With `--strict`, schema and capabilities | Effect in OPA |
|---|---|---|---|---|---|
| Misspelled fact field | caught by compiler (CS1061) | — | not caught | not caught | 37 reports differ, 8 with a weaker level, 0 incomplete |
| Misspelled policy field | caught by compiler (CS1061) | — | not caught | caught | 51 reports differ, 0 with a weaker level, 0 incomplete |
| Misspelled level | caught by compiler (CS0117) | — | not caught | not caught | 395 reports differ, 111 with a weaker level, 0 incomplete |
| Last case left out | not caught | 95 reports differ, 0 with a weaker level, 0 incomplete | not caught | not caught | 95 reports differ, 0 with a weaker level, 95 incomplete |
| One argument too few | caught by compiler (CS7036) | — | caught | caught | — |
| Policy reads the clock | caught by CH.Purity (FC012) | — | not caught | caught | depends on the day it runs |
| Arguments in the wrong order | not caught | 1577 reports differ, 183 with a weaker level, 0 incomplete | not caught | not caught | 1577 reports differ, 183 with a weaker level, 0 incomplete |
| Misspelled finding code | not caught | 66 reports differ, 3 with a weaker level, 0 incomplete | not caught | not caught | 66 reports differ, 3 with a weaker level, 0 incomplete |
| Expiry off by one day | not caught | 26 reports differ, 0 with a weaker level, 0 incomplete | not caught | not caught | 26 reports differ, 0 with a weaker level, 0 incomplete |

## How much depends on the Rego style

The policy above is a direct port. Two of its mistakes are caught when the rule is written another way. Each rewritten policy first gave the agreed answer on every case.

| Mistake | `opa check` | With `--strict`, schema and capabilities |
|---|---|---|
| Misspelled level, with levels as named constants | caught | caught |
| Misspelled fact field, with the fact read through `input` | not caught | caught |

## Input without null fields

Some JSON writers leave out a field that is null. With the unchanged policy and those fields removed from the input: 1696 reports differ, 199 with a weaker level, 0 incomplete. OPA gives no error.
