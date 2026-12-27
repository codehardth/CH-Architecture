# Observed outcomes

Each row uses one fixture. CALM checks its declared model. Guardian uses the compiler analyzer. ArchLinterNet and ArchUnitNET check its assemblies.

A pass means no blocking finding under this policy. Guardian unmapped means AG000 stopped the build. NS is an extra ArchLinterNet run with the assembly contract removed.

[Method and interpretation](../README.md) · [Oracle](../cases.yaml) · [Evidence](evidence.json)

| Case | Group | CALM | Guardian | ArchLinterNet | ArchUnitNET | NS |
|---|---|---|---|---|---|---|
| allow-SC | pairs | pass | pass | pass | pass | pass |
| allow-SD | pairs | pass | pass | pass | pass | pass |
| allow-DC | pairs | pass | pass | pass | pass | pass |
| deny-CD | pairs | reject | reject | reject | reject | pass |
| deny-CS | pairs | reject | reject | reject | reject | pass |
| deny-DS | pairs | reject | reject | reject | reject | pass |
| alias | shape | reject | reject | reject | reject | pass |
| signature | shape | reject | reject | reject | reject | reject |
| generic | shape | reject | reject | reject | reject | reject |
| typeof | shape | reject | reject | reject | reject | pass |
| model-only | drift | reject | pass | pass | pass | pass |
| code-only | drift | pass | reject | reject | reject | pass |
| unused-ref | scope | reject | pass | pass | pass | pass |
| unmapped | scope | reject | unmapped | reject | pass | reject |
| clock | effect | pass | pass | pass | pass | pass |
| mutation | effect | pass | pass | pass | pass | pass |
| flip | switch | reject | reject | reject | reject | pass |

56/56 expected decisions matched. 12 code observations in scope and effect are exploratory. The extra NS runs are outside the score.
