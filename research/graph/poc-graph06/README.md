# POC-GRAPH06 · Performance and memory

[Runner](benchmark.py) · [In-process timer](Profile.cs) · [Budgets](budgets.json) · [Samples](results.json) · [Setup](../../ddd/poc-ddd03a/README.md)

~~~sh
python3 -B benchmark.py --smoke
python3 -B benchmark.py
python3 -B benchmark.py --report "$PRIVATE/observed.json"
~~~

Linux x64, Python 3.12 and SDK 10.0.1xx. The smoke run uses 32 nodes. The full run adds 128 and 256, with every directed pair connected except self-edges. The private input is a verified 14O report. A cold process packs a generated graph or imports the report, writes a snapshot and exits. Record the median and worst of three processes and require identical payload digests. This includes process startup and excludes compilation of the target solution.

Profile measures one disk reload with validation, index construction and 101 warm queries on that index. Dense queries traverse DependsOn+ including cycles. The 14O query starts at the first recorded witness and follows Calls+ HasEffect. Percentiles use nearest rank. Serialized responses must match the first query. The harness checks an expected effect or every dense endpoint. Serialization occurs outside the timed search. Peak memory is the maximum child RSS of measured cold and profile processes, excluding the Python driver. Incremental verification records peak single-process RSS and elapsed time separately.

Budgets are research indicators, never product gates. CI checks equality without enforcing machine-specific timings. Incomplete inventories stay separately flagged. The before and after samples ran one after another on an otherwise idle machine. Each row records the load per CPU when its run started, so a busy run can be recognized. Repeat both sides on one machine before comparing them. The 14O sample is older and was recorded under other load. The traversal now marks a search state when queued, preserving advance-before-repeat and evidence classes while avoiding allocation of duplicate paths.
