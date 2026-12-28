"""Observe committed rows and broker state across real worker deaths."""

import argparse
import json
import os
import signal
import subprocess
import sys
import time
from collections import Counter
from contextlib import ExitStack, contextmanager
from dataclasses import asdict, dataclass, replace
from uuid import uuid4

import jsonschema
import pika
import psycopg
import yaml
from psycopg import sql


@contextmanager
def checked():
    """Use the same CLI failure path for fixture loading and replay."""
    try:
        yield
    except (
        RuntimeError,
        ValueError,
        OSError,
        LookupError,
        TypeError,
        subprocess.SubprocessError,
        psycopg.Error,
        pika.exceptions.AMQPError,
        jsonschema.exceptions.ValidationError,
        jsonschema.exceptions.SchemaError,
        yaml.YAMLError,
    ) as error:
        if __name__ != "__main__":
            raise
        print(f"CHECK FAILED — {error}", file=sys.stderr)
        sys.exit(2)


# pipeline loads the two MQ02 documents when imported, before any service I/O.
with checked():
    import pipeline as app


def check(value, expected, label):
    if value != expected:
        raise RuntimeError(f"{label}: expected {expected!r}, observed {value!r}")


@dataclass(frozen=True)
class State:
    orders: int
    outbox: int
    sent: int
    ready: int
    inbox: int
    reservations: int


EMPTY = State(0, 0, 0, 0, 0, 0)
PENDING = State(1, 1, 0, 0, 0, 0)
CONFIRMED = State(1, 1, 0, 1, 0, 0)
QUEUED = State(1, 1, 1, 1, 0, 0)
UNACKED = State(1, 1, 1, 1, 1, 1)
DONE = State(1, 1, 1, 0, 1, 1)
LOST = State(1, 1, 1, 0, 0, 0)


@dataclass(frozen=True)
class Case:
    stage: str
    point: str
    stopped: State
    recovered: State = DONE
    violation: str | None = None


CASES = [
    Case("producer", "no-broker-config", PENDING),
    Case("producer", "order-inserted", EMPTY),
    Case("producer", "outbox-inserted", EMPTY),
    Case("producer", "order-committed", PENDING),
    Case("producer", "reject-order", EMPTY, EMPTY),
    Case("relay", "relay-locked", PENDING),
    Case("relay", "unroutable", PENDING),
    Case("relay", "broker-confirmed", CONFIRMED),
    Case("relay", "outbox-marked", CONFIRMED),
    Case("relay", "relay-committed", QUEUED),
    Case("consumer", "message-received", QUEUED),
    Case("consumer", "inbox-inserted", QUEUED),
    Case("consumer", "reservation-inserted", QUEUED),
    Case("consumer", "reject-reservation", QUEUED),
    Case("consumer", "inventory-committed", UNACKED),
    Case("consumer", "acknowledged", DONE),
    Case("consumer", "normal", DONE),
    # Broken variants must have a visible consequence, even when retry hides it.
    Case(
        "producer",
        "order-only",
        replace(EMPTY, orders=1),
        replace(EMPTY, orders=1),
        "order-without-event",
    ),
    Case("producer", "publish-before-commit", replace(EMPTY, ready=1), DONE, "orphan-publication"),
    Case("relay", "mark-before-publish", LOST, LOST, "missing-delivery"),
    Case("consumer", "ack-before-commit", LOST, LOST, "missing-delivery"),
    Case(
        "consumer",
        "receipt-only",
        replace(QUEUED, inbox=1),
        replace(DONE, reservations=0),
        "receipt-without-effect",
    ),
    Case(
        "consumer",
        "effect-only",
        replace(QUEUED, reservations=1),
        replace(DONE, reservations=2),
        "effect-without-receipt",
    ),
]


def violations(s):
    findings = []
    if s.orders != s.outbox:
        findings.append("order-without-event")
    if s.ready and not s.orders:
        findings.append("orphan-publication")
    if s.sent and not (s.ready or s.inbox):
        findings.append("missing-delivery")
    if s.inbox and not s.reservations:
        findings.append("receipt-without-effect")
    if s.reservations and not s.inbox:
        findings.append("effect-without-receipt")
    if s.reservations > 1:
        findings.append("duplicate-effect")
    return findings


@contextmanager
def sandbox(name):
    tables = (app.ROOT / "tables.sql").read_text().split("-- inventory")
    with app.database("pg_catalog") as admin, app.channel() as ch, ExitStack() as stack:
        stores = []
        for suffix, ddl in zip(["_orders", "_inventory"], tables, strict=True):
            schema = name + suffix
            ident = sql.Identifier(schema)
            admin.execute(sql.SQL("CREATE SCHEMA {}").format(ident))
            stack.callback(admin.execute, sql.SQL("DROP SCHEMA {} CASCADE").format(ident))
            db = stack.enter_context(app.database(schema))
            db.execute(ddl)
            stores.append(db)
        ch.exchange_declare(exchange=name, exchange_type="direct", durable=True)
        stack.callback(ch.exchange_delete, exchange=name)
        ch.queue_declare(queue=name, durable=True)
        stack.callback(ch.queue_delete, queue=name)
        ch.queue_bind(queue=name, exchange=name, routing_key=app.ROUTE)
        yield *stores, ch


def queue_counts(name):
    # A passive AMQP declaration hides deliveries still owned by a dead worker.
    # Ask the queue for both counters in a single broker-side snapshot.
    container = os.environ.get("MQ03_RABBIT_CONTAINER")
    prefix = ["docker", "exec", container] if container else []
    vhost = pika.URLParameters(os.environ["MQ03_AMQP"]).virtual_host
    result = subprocess.run(
        [
            *prefix,
            "rabbitmqctl",
            "-q",
            "list_queues",
            "-p",
            vhost,
            "name",
            "messages_ready",
            "messages_unacknowledged",
            "--formatter=json",
        ],
        check=True,
        stdout=subprocess.PIPE,
        text=True,
        timeout=15,
    )
    for row in json.loads(result.stdout):
        if row["name"] == name:
            return row["messages_ready"], row["messages_unacknowledged"]
    raise RuntimeError(f"Queue {name} missing from broker snapshot")


def settled_ready(name, expected_ready, timeout=5):
    deadline = time.monotonic() + timeout
    while True:
        ready, unacked = queue_counts(name)
        if (ready, unacked) == (expected_ready, 0):
            return ready
        if time.monotonic() >= deadline:
            raise RuntimeError(
                f"{name}: expected ready={expected_ready}, unacknowledged=0, "
                f"observed ready={ready}, unacknowledged={unacked}"
            )
        time.sleep(0.1)


def observe(orders, inventory, name, expected_ready):
    ready = settled_ready(name, expected_ready)
    o = orders.execute("SELECT id,body FROM orders").fetchall()
    out = orders.execute("SELECT message_id,order_id,headers,body,sent FROM outbox").fetchall()
    receipts = inventory.execute("SELECT message_id,headers,body FROM inbox").fetchall()
    effects = inventory.execute("SELECT message_id,order_id,units FROM reservations").fetchall()
    # Counts alone would accept a record for the wrong message.
    for row in o:
        check(row, (app.ORDER["id"], app.ORDER), "order identity")
    for row in out:
        check(row[:4], (app.EVENT_ID, app.ORDER["id"], app.HEADERS, app.ORDER), "outbox identity")
    for row in receipts:
        check(row, (app.EVENT_ID, app.HEADERS, app.ORDER), "receipt identity")
    for row in effects:
        check(row, (app.EVENT_ID, app.ORDER["id"], 1), "reservation identity")
    return State(len(o), len(out), sum(row[-1] for row in out), ready, len(receipts), len(effects))


def worker(name, case):
    env = os.environ.copy()
    if case.point == "no-broker-config":
        env.pop("MQ03_AMQP", None)
    result = subprocess.run(
        [sys.executable, app.ROOT / "worker.py", name, case.stage, case.point],
        check=False,
        env=env,
        stdout=subprocess.PIPE,
        text=True,
        timeout=30,
    )
    normal = {
        "normal": "completed",
        "no-broker-config": "completed",
        "reject-order": "constraint-rejected",
        "reject-reservation": "constraint-rejected",
        "unroutable": "unroutable",
    }
    check(result.returncode, 0 if case.point in normal else -signal.SIGKILL, case.point)
    check(result.stdout.strip(), normal.get(case.point, case.point), "fault reached")
    return normal.get(case.point, "SIGKILL")


def noop(_):
    pass


def run(case):
    name = "mq03_" + uuid4().hex
    with sandbox(name) as (orders, inventory, ch):
        if case.stage != "producer":
            app.produce(orders, noop)
        if case.stage == "consumer":
            app.relay(orders, ch, name, noop)
        if case.point == "unroutable":
            ch.queue_unbind(queue=name, exchange=name, routing_key=app.ROUTE)
        stop = worker(name, case)
        before = observe(orders, inventory, name, case.stopped.ready)
        check(before, case.stopped, case.point + " after stop")
        check(violations(before), [case.violation] if case.violation else [], "invariant at stop")

        if case.point == "unroutable":
            ch.queue_bind(queue=name, exchange=name, routing_key=app.ROUTE)
        # Replay the identical order after an uncertain producer outcome only.
        # A deliberately rejected order remains rejected.
        if case.stage == "producer" and case.point != "reject-order":
            app.produce(orders, noop)
        deliveries = []
        with app.channel() as retry:
            app.relay(orders, retry, name, noop)
            for _ in range(4):
                received = app.consume(inventory, retry, name, noop)
                if received is None:
                    break
                deliveries.append(received)
            else:
                raise RuntimeError("Queue did not drain")
        after = observe(orders, inventory, name, case.recovered.ready)
        check(after, case.recovered, case.point + " after recovery")
        # The same message ID may be published twice, or redelivered after a lost ACK.
        expected_deliveries = before.ready + after.sent - before.sent
        check(len(deliveries), expected_deliveries, "recovery deliveries")
        check(
            sum(d["applied"] for d in deliveries),
            after.reservations - before.reservations,
            "effects",
        )
        for d in deliveries:
            check(d["messageId"], app.EVENT_ID, "stable message id")
            check(d["redelivered"], case.stage == "consumer", "requeue flag")
        return {
            "stage": case.stage,
            "point": case.point,
            "stop": stop,
            "afterStop": asdict(before),
            "afterRecovery": asdict(after),
            "deliveries": deliveries,
            "stopViolations": violations(before),
            "recoveryViolations": violations(after),
            "status": "block" if violations(before) or violations(after) else "pass",
        }


def reports(rows):
    counts = Counter(r["status"] for r in rows)
    check(len({r["point"] for r in rows}), len(CASES), "scenario inventory")
    check(counts["block"], sum(bool(c.violation) for c in CASES), "blocked controls")
    summary = f"{len(rows)} cases · {counts['pass']} reference passes · {counts['block']} blocked controls"
    print(summary)
    md = [
        "# POC-MQ03 · Transaction boundaries",
        "",
        "[Method](../README.md) · [Evidence](evidence.json) · [Scenarios](../run.py)",
        "",
        summary,
        "",
        "The state columns count orders / outbox / marked sent / ready messages / receipts / reserved units.",
        "Deliveries count only messages read during recovery. A blocked control remains blocked if a retry hides its original fault.",
        "",
        "| Point | Stop | After stop | After recovery | Deliveries | Decision | Findings |",
        "|---|---|---|---|---:|---|---|",
    ]

    def fmt(s):
        return " / ".join(str(v) for v in s.values())

    for r in rows:
        reasons = list(dict.fromkeys(r["stopViolations"] + r["recoveryViolations"]))
        md.append(
            "| "
            + " | ".join(
                [
                    r["point"],
                    r["stop"],
                    fmt(r["afterStop"]),
                    fmt(r["afterRecovery"]),
                    str(len(r["deliveries"])),
                    r["status"],
                    ", ".join(reasons) or "—",
                ]
            )
            + " |"
        )
    return {
        "outcomes.md": "\n".join(md) + "\n",
        "evidence.json": json.dumps({"counts": counts, "rows": rows}, indent=2, ensure_ascii=False)
        + "\n",
    }


def main():
    parser = argparse.ArgumentParser()
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--check", action="store_true")
    group.add_argument("--write", action="store_true")
    args = parser.parse_args()
    rows = []
    for case in CASES:
        print(case.point, flush=True)
        rows.append(run(case))
    for filename, content in reports(rows).items():
        path = app.ROOT / "results" / filename
        if args.write:
            path.parent.mkdir(exist_ok=True)
            path.write_bytes(content.encode())
        elif path.read_bytes() != content.encode():
            raise RuntimeError(f"Stale evidence in {filename}")


if __name__ == "__main__":
    with checked():
        main()
