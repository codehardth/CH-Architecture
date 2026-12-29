# POC-DDD04 · Ubiquitous language consistency

[Replay](../poc-ddd03/README.md) · [Names](Names.cs) · [Glossary and fixture senses](terms.json) · [Comparison](language.py)

Roslyn identifies declarations. The experiment uses namespace conventions for the three roles and splits PascalCase identifiers into words. It follows `UsesTerm` within a context and compares one matching glossary term against a separately annotated usage. Account may mean ledger in Billing and identity in Access. An identity sense in Billing produces a suggestion. Missing meanings or ambiguous term matches stay unresolved.

The usage annotations are synthetic. A name alone cannot determine meaning. A domain owner must label real examples before evaluating these suggestions. The experiment has no blocking rule or automatic rename.
