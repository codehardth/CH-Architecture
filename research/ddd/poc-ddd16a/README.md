# POC-DDD16A · Strategic DDD validation

[Evaluator](evaluate.py) · [Controls](../poc-ddd03a/verify.py) · [Results](../poc-ddd03a/results/observations.md)

Generate a private review packet from a [Phase 7 survey](../poc-ddd03a/README.md). Keep named inputs and outputs outside the repository.

~~~sh
python3 -B evaluate.py "$SURVEY" --review-pack "$PRIVATE/review.json"
python3 -B evaluate.py "$SURVEY" --labels "$PRIVATE/reviewed.json"
~~~

The packet holds a fingerprint of the source, mapping and partition reports. Keep the fingerprint, fill in reviewedBy and set documented context labels in types. The evaluator rejects mismatched revisions, duplicate cases and unknown types. The fingerprint detects drift and is not a signature. Separate the people supplying expected labels from those configuring policy evidence. Keep unsupported roles null. Add known missing pairs as explicit checks to test recall beyond the proposed directions. Such a case counts as a miss only when the reviewer states that the inventory was fully assessed, with completePairs for directions and completeImports for domain imports.

For each case supply a boolean label or null. True denotes the presence of a dependency for DDD03 and a conflict or bypass for the other rules. Unlabeled rows and rows with missing evidence are counted separately. The selected fixtures exercise these checks.

| Rule | Case key | Evidence under rules |
|---|---|---|
| DDD02 | consumer, provider | allowed is a list of permitted directed pairs. A missing pair needs completePairs, as in DDD03 |
| DDD03 | consumer, provider | A present pair is observed. Missing pairs remain unresolved unless the reviewer supplies completePairs for a fully assessed scope |
| DDD04 | context, PascalCase word, qualified type | glossary maps context then word to meaning. senses maps type then word to usage meaning. A missing word always remains unresolved |
| DDD05 | domain type, imported type | vendorTypes lists external types. translations contains explicitly permitted pairs. A missing import remains unresolved unless the reviewer supplies completeImports |
| DB05 | actor, Reads or Writes, table | owners maps table to context. executed contains effective SQL observations. shares lists permitted triples |

Example policy fragment

~~~json
{
  "allowed": [["Shipping","Sales"]],
  "glossary": {"Sales":{"Account":"ledger"}},
  "senses": {"Sales.CloseAccount":{"Account":"identity"}},
  "vendorTypes": ["Partner.Reply"],
  "translations": [],
  "owners": {"orders":"Sales"},
  "executed": [["Shipping","Writes","orders"]],
  "shares": []
}
~~~

The generated inventory contains proposals. A word can be incidental, and an imported type need not be external. Add DB05 cases only with effective observations, including the authorized connection role, from a separate replay. The evaluator does not connect to a database.

## Separate structural comparison

For the [public sample](https://github.com/kgrzybek/modular-monolith-with-ddd/tree/91c8ef24b4cb6ef558c95d8267fa07d68c7059f8), use a source-only survey of its src directory and pass `--module-proxy` to the evaluator. The evaluator loads directory labels after grouping and checks resolved inter-module references against the documented integration-event convention. Paths supply a structural proxy, not business ownership. This test has no owner labels.

Pairwise counts compare same-module versus different-module predictions, independent of cluster names. Unassigned pairs are outside the confusion matrix and reduce coverage. The comparisons share types and are not statistically independent. No universal precision or recall follows from these totals.
