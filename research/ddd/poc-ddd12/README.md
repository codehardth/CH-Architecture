# POC-DDD12 · Domain event lifecycle

[Issue decision](Issue.cs) · [Outbox replay](events.py) · [MQ06 ownership](../../messaging/poc-mq06/Policy.cs) · [Run Phase 5](../poc-ddd10/README.md#run-phase-5)

The issue decision calls the Phase 4 lifecycle and raises InvoiceIssued only when issuing a draft succeeds. The handler collects the event, translates it to billing.invoice-issued.v1 and writes the invoice and outbox in one transaction. The handler checks that the issued invoice and event agree on ID, revision and amount. The update must match exactly one draft at the preceding revision. A conflict keeps the event pending and prevents the outbox write. On commit the handler clears pending events. On rollback the event remains pending and there is no message to publish. A second database records consumer receipts and payments.

The pattern `Raises <Handles Calls HasEffect` connects the aggregate to the published contract. The history checks ordering and the consumer table checks multiplicity because identical graph observations may collapse. The offline delivery records run through the original MQ06 contract policy with Billing as owner and Payments as receiver.

| Control | Expected observation |
|---|---|
| Success, rejection, rollback | One payment, no event, retained pending event respectively |
| Mismatched invoice ID or event revision | Save conflict, no outbox entry or payment |
| Missing invoice or stale revision | Zero rows updated, event retained and no delivery |
| Publish before rollback | A payment survives even though the invoice stays a draft |
| Lost outbox entry, failure to clear | Missing publication or a stale pending event |
| Wrong publisher, internal event leak | MQ06 reports WrongPublisher or UnknownEvent |
| Redelivery, disabled deduplication | Two attempts produce one payment with the inbox guard and two without it |

These fourteen trials simulate delivery locally. They do not measure a live broker, publisher confirms or cross-process recovery.
