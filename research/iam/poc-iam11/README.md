# POC-IAM11 · Attribute-based approval

[Cases](Scenarios.cs) · [Results](results/outcomes.md) · [Decision](Approval.cs) · [Run](../policy-lab/README.md)

**สิทธิ์อนุมัติอย่างเดียวไม่พอ** ผู้อนุมัติต้องอยู่ใน tenant และแผนกเดียวกับเอกสาร และต้องไม่ใช่ผู้ขอเอง

The sample allows a pending THB invoice only within a signed employee limit, with an inclusive maximum and a positive amount in minor units. The illustrative window opens at 02:00 UTC and closes at 10:00 UTC. A freeze denies approval. A missing employee attribute, resource attribute or environmental signal denies access. A malformed numeric limit is treated as missing. [Rule controls](../policy-lab/Controls.cs) blank each required attribute in turn, including when the caller and the invoice are blank in the same way.

The [HTTP adapter](../poc-iam10/Runtime.cs) takes identity evidence from the validated principal, then obtains the invoice and clock from server-side fixtures. Each request also supplies untrusted tenant, limit and permission headers. The policy ignores them. The pure decision receives materialized values and never reads the clock. The test checks each decision against explicit outcomes, including the reason and handler count. The server-side case selector is test instrumentation. No live invoice store or payment system participates.
