# POC-IAM06 · Multi-tenant isolation

[Observed pairs](results/outcomes.md) · [Scenarios](Cases.cs) · [Rule](Policy.cs) · [Reproduction](../authorization/README.md)

**ถ้าเลขออเดอร์และเจ้าของเหมือนกัน การตรวจเจ้าของอย่างเดียวจะมองไม่เห็นการข้าม tenant** ชุดทดลองสร้างออเดอร์หมายเลข 7 ให้ Alice ทั้ง north และ south แต่ token อนุญาตเฉพาะ north

Eleven guarded pairs compare the verified tenant with the HTTP route or message target. A supplied tenant assertion must match both, including case. Missing, empty and conflicting tenant evidence stays distinct. A token that carries two tenant values names no single tenant and is refused. The tenant decision precedes the order lookup, including when the order does not exist. The same tenant still requires ownership or a valid service contract.

Seven controls skip only that comparison. Four controls returned a marker for a read and three committed a write on each path. These include an inconsistent assertion on a local order as well as actual foreign access. Every operation checks the version of all eight rows before and after execution. Results measure application-level isolation with composite PostgreSQL keys. They do not evaluate database row-level security or administrative connections.
