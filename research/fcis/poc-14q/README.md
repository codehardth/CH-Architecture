# POC-14Q · Temporal consistency across layers

[Handler](Handler.cs) · [Run Phase 4](../poc-14g/README.md#run-phase-4) · [Fault observations](../poc-14g/results/evidence.json)

The audit date belongs to UTC. Booking, decision and invoice period belong to Asia/Bangkok. The application reads the clock once and passes the selected period into the lifecycle decision. The harness observes each call to the scripted clock. It checks both dates and reads the invoice and outbox back from SQLite on a second connection.

Replay one microsecond before, exactly at and one microsecond after March 31, 2026 at 17:00 UTC. Each of five routes runs twice per instant on each host with the same command key, identity and input times. The 60 executions use fresh databases to test reproducibility. Duplicate delivery is covered separately by [14P](../poc-14p/README.md).

| Entry | UTC host | Bangkok host |
|---|---|---|
| API and import | Both store March, April, April | Both store March, April, April |
| Read the clock again | Three extra reads, one wrong month | Three extra reads, one wrong month |
| Use UTC for Billing | Two wrong months | Two wrong months |
| Use the host calendar | Two wrong months | No visible drift |

Counts are per three distinct instants. The snapshot records anomalies once per host and route. Equal dates alone would miss the extra read at and after midnight. Matching host and business zones can also hide a dependency. The fixture does not infer a business calendar for arbitrary code.

Separately, each host sends the same three instants to the API and import handlers with a `+07:00` offset. The full decision must match the UTC input, including the UTC audit date even when the supplied local date has advanced to April. These handler checks do not add database runs.
