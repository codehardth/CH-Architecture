# POC-IAM07 · Service-to-service authorization

[Observed pairs](results/outcomes.md) · [Scenarios](Cases.cs) · [Rule](Policy.cs) · [Transport and reproduction](../authorization/README.md)

**คำสั่งที่ส่งถึงคิวได้ยังต้องผ่านการตรวจสิทธิ์ของ service** เมื่อถอดกฎทีละข้อ พบว่า client ที่อยู่นอกรายชื่อเขียนข้อมูลได้ บัญชีที่ไม่มี scope เขียนได้ และ service ที่ได้รับอนุญาตให้เขียนอย่างเดียวกลับอ่านได้

Eight guarded pairs exercise Keycloak client credentials, approved clients, dispatch scope, action permission, audience, operation and service-owned targets. The two test clients limited and no-scope are on the approved list to isolate permission and scope failures. Only inventory may complete the intended write in this cohort. Three controls remove one restriction at a time. The command's claimed client is always inventory, including for reporter.

Unlike [IAM04](../poc-iam04/README.md), the worker receives actual RabbitMQ deliveries. The test dispatcher validates the original token and binds a random single-use reference to the approved context and exact request in PostgreSQL. The worker checks the target and evaluates the application policy. Eleven extra deliveries cover a positive write, replay, an unknown reference and four altered targets followed by reuse attempts. Only the positive write may change data.

This is one design for an immediate handoff. It assumes trusted database writers. It does not test token revalidation at consumption, delayed delivery, credential revocation or crash recovery. See [MQ10](../../messaging/poc-mq10/README.md) for separate recovery experiments.
