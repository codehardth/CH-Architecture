"""Offline DISC05 route replay with producer state from POC-14P and a durable consumer ledger."""
from collections import Counter
from contextlib import closing
from copy import deepcopy
from dataclasses import asdict
import json
from pathlib import Path
import sqlite3
from tempfile import TemporaryDirectory

from transaction import Command, decide, initialize, observe, persist


def baseline(engine, scenario):
    file = Path(__file__).resolve().parents[2] / "discovery/poc-disc05/results/evidence.json"
    row, = (r for r in json.loads(file.read_bytes()) if (r["engine"], r["scenario"]) == (engine, scenario))
    return row


def deliver(database, event, receipt, attempt, deduplicate):
    # A retry redelivers the same event after the consumer commits but before an acknowledgement.
    with closing(sqlite3.connect(database)) as db, db:
        values = (event["event"], receipt["queue"], receipt["handler"], event["amount"])
        db.execute("INSERT INTO deliveries VALUES (?,?,?,?,?)", (attempt, *values))
        first = db.execute("INSERT OR IGNORE INTO inbox VALUES (?,?,?)", values[:3]).rowcount
        if first or not deduplicate:
            db.execute("INSERT INTO effects VALUES (?,?,?,?)", values)


def replay(source, fault=None):
    command = Command("c-42", 42)
    domain = asdict(decide(command))
    with TemporaryDirectory() as tmp:
        producer, consumer = (Path(tmp) / f"{role}.db" for role in ("orders", "stock"))
        initialize(producer)
        persist(producer, command)
        persist(producer, command)
        outbox, = observe(producer)["outbox"]
        if fault == "outbox":
            outbox["command"] = "different"
        with closing(sqlite3.connect(consumer)) as db:
            db.executescript("""
                CREATE TABLE deliveries(attempt, event, queue, handler, amount);
                CREATE TABLE inbox(event, queue, handler, PRIMARY KEY(event, queue, handler));
                CREATE TABLE effects(event, queue, handler, amount);
            """)
        receipt_rows = deepcopy(source["receipts"])
        if fault == "missing":
            receipt_rows.pop()
        if fault == "handler":
            receipt_rows[0]["handler"] = "Shop.Wrong"
        sent = dict(source["published"])
        if fault == "exchange":
            sent["exchange"] = "other"
        if fault == "contract":
            receipt_rows[0]["contract"] = "Shop.OrderCancelled"
        for attempt in (1, 2):
            for receipt in receipt_rows:
                event = dict(outbox)
                if attempt == 2 and fault == "retry-id":
                    event["event"] += "/changed"
                deliver(consumer, event, receipt, 1 if fault == "attempt" else attempt, fault != "duplicate")
        with closing(sqlite3.connect(consumer)) as db:
            deliveries = list(db.execute("SELECT * FROM deliveries ORDER BY rowid"))
            effects = list(db.execute("SELECT * FROM effects ORDER BY rowid"))
    return dict(command=asdict(command), domain=domain, outbox=outbox, sent=sent, receipts=receipt_rows,
                deliveries=deliveries, effects=effects)


def gaps(source, trace):
    findings = []
    event = asdict(decide(Command(**trace["command"])))
    if event != trace["domain"] or event != trace["outbox"]:
        findings.append("event-chain")
    routes = [r for r in source["routes"] if r["contract"] == event["contract"]]
    if routes != [trace["sent"]] or trace["sent"] != source["published"]:
        findings.append("route")
    expected = [r for r in source["listeners"] if r["contract"] == event["contract"]]

    def destinations(rows):
        return Counter((r["queue"], r["durable"]) for r in rows)

    if not expected or destinations(expected) != destinations(source["destinations"]):
        findings.append("destination")

    def identity(row):
        return tuple(row[k] for k in ("service", "queue", "contract", "handler"))

    if Counter(map(identity, expected)) != Counter(map(identity, trace["receipts"])):
        findings.append("receipt")
    targets = Counter((event["event"], r["queue"], r["handler"], event["amount"]) for r in expected)
    attempts = Counter((i, *target) for i in (1, 2) for target in targets.elements())
    if Counter(map(tuple, trace["deliveries"])) != attempts:
        findings.append("retry")
    if Counter(map(tuple, trace["effects"])) != targets:
        findings.append("effect")
    return findings
