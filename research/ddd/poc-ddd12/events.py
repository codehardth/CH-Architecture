"""Local outbox and independent consumer. Publication is an offline delivery attempt."""
from contextlib import closing
import json
import sqlite3
from study import BILLING, Trial, check, cli

ROOT = "AggregateRoot:Invoice"
EVENT = "DomainEvent:InvoiceIssued"
DISPATCH = "Handler:Dispatch"
SEND = "Method:Send"
CONTRACT = "billing.invoice-issued.v1"


def replay(folder, name, issue, fault=None):
    t = Trial("DDD12/" + name)
    producer, consumer = folder / (name + ".out"), folder / (name + ".in")
    with closing(sqlite3.connect(producer)) as db:
        db.executescript("""
            CREATE TABLE invoice(id PRIMARY KEY, revision, stage);
            CREATE TABLE outbox(id PRIMARY KEY, body);
        """)
        with db:
            db.execute("INSERT INTO invoice VALUES(41,?,?)",
                       (1, "draft") if issue["raised"] else (2, "issued"))
    with closing(sqlite3.connect(consumer)) as db:
        db.executescript("""
            CREATE TABLE inbox(id PRIMARY KEY);
            CREATE TABLE payments(id, invoice, amount);
        """)
    pending = []
    t.raised = issue["raised"]
    history = []
    publications, receipts = [], []
    if issue["raised"]:
        pending.append(issue["raised"])
        t.edge(ROOT, "Raises", EVENT, pending[0]["commandKey"])
        history.append("raise")

    def send(message):
        number = len(publications) + 1
        history.append("publish")
        t.edge(DISPATCH, "Calls", SEND, f"attempt {number}")
        t.edge(SEND, "HasEffect", "Effect:" + message["event"], message["id"])
        publications.append(dict(number=number, event=message["event"], service=message["owner"],
                                 key="invoice.issued"))
        receipts.append(dict(number=number, queue="payments", service="Payments"))
        with closing(sqlite3.connect(consumer)) as db, db:
            first = db.execute("INSERT OR IGNORE INTO inbox VALUES(?)", (message["id"],)).rowcount
            if first or fault == "duplicate":
                db.execute("INSERT INTO payments VALUES(?,?,?)",
                           (message["id"], message["invoice"], message["amount"]))

    for raised in list(pending):
        history.append("collect")
        t.edge(DISPATCH, "Handles", EVENT, raised["commandKey"])
        message = dict(id=raised["commandKey"] + "/v1", invoice=raised["invoiceId"],
                       revision=raised["revision"], amount=raised["amount"],
                       event="InvoiceIssued" if fault == "leak" else CONTRACT,
                       owner="Payments" if fault == "owner" else "Billing")
        with closing(sqlite3.connect(producer)) as db, db:
            row = issue["save"]
            matches = (row is not None and row.get("stage") == "issued" and
                       row.get("id") == raised["invoiceId"] and
                       row.get("revision") == raised["revision"] and
                       row.get("amount") == raised["amount"])
            if not matches or db.execute(
                    "UPDATE invoice SET revision=:revision, stage=:stage "
                    "WHERE id=:id AND stage='draft' AND revision=:revision-1", row).rowcount != 1:
                db.rollback()
                history.append("save-conflict")
                continue
            if fault != "lost":
                db.execute("INSERT INTO outbox VALUES(?,?)", (message["id"], json.dumps(message)))
            if fault == "early":
                send(message)
            if fault in ("rollback", "early"):
                db.rollback()
                history.append("rollback")
                continue
        history.append("commit")
        if fault != "uncleared":
            pending.clear()
            history.append("clear")

    with closing(sqlite3.connect(producer)) as db:
        invoice_id, revision, stage = db.execute("SELECT id,revision,stage FROM invoice").fetchone()
        invoice = [revision, stage]
        rows = [json.loads(body) for body, in db.execute("SELECT body FROM outbox")]
    for message in rows:
        check((invoice_id, revision, stage) == (message["invoice"], message["revision"], "issued"),
              "outbox does not match committed invoice")
        send(message)
        if fault in ("redelivery", "duplicate"):
            send(message)
    with closing(sqlite3.connect(consumer)) as db:
        payments = [list(row) for row in db.execute("SELECT * FROM payments ORDER BY rowid")]
    t.state = dict(invoice=invoice, pending=len(pending), history=history, payments=payments,
                   outbox=[m["id"] for m in rows])
    t.delivery = dict(publications=publications, bindings=[dict(queue="payments", pattern="invoice.issued")],
                      receipts=receipts)
    t.ask("raised", ROOT, "Raises")
    t.ask("published", ROOT, "Raises <Handles Calls HasEffect")
    return t


def ownership(trials):
    results = cli(BILLING, "ownership", data=[t.delivery for t in trials])
    for t, result in zip(trials, results, strict=True):
        t.state["mq06"] = [f["code"] for f in result["findings"]]


def assess(t):
    s = t.state
    route, history = t.ends("published"), s["history"]
    if not t.ends("raised"):
        return "rejected" if not history and not s["payments"] and not s["outbox"] else "orphan"
    if "save-conflict" in history:
        check(not route and not s["outbox"] and not s["payments"] and s["pending"] == 1 and
              s["invoice"] == [1, "draft"], "save conflict left side effects")
        return "save-conflict"
    if "rollback" in history:
        if route or s["payments"]:
            return "premature-publication"
        return "rollback" if s["pending"] == 1 and not s["outbox"] and s["invoice"] == [1, "draft"] else "lost"
    if "publish" in history and history.index("publish") < history.index("commit"):
        return "premature-publication"
    if s["invoice"] != [t.raised["revision"], "issued"]:
        return "invoice-mismatch"
    if s["pending"] or history[:4] != ["raise", "collect", "commit", "clear"]:
        return "not-cleared"
    if not route or not s["outbox"]:
        return "lost"
    if route != {CONTRACT}:
        return "internal-leak"
    if s["mq06"]:
        return "ownership"
    if len(s["payments"]) != 1:
        return "duplicate-effect"
    key = t.raised["commandKey"] + "/v1"
    check(s["outbox"] == [key] and s["payments"][0] == [key, t.raised["invoiceId"], t.raised["amount"]],
          "payment or outbox does not match event")
    return "delivered"
