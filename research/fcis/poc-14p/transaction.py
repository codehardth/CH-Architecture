"""Observe commits from independent SQLite connections, including the failed attempt."""
from contextlib import closing
from dataclasses import asdict, dataclass
from pathlib import Path
import json
import sqlite3
from tempfile import TemporaryDirectory


@dataclass(frozen=True)
class Command:
    key: str
    amount: int


@dataclass(frozen=True)
class Event:
    command: str
    event: str
    contract: str
    amount: int


def decide(command):
    if not command.key or command.amount < 1:
        raise ValueError("invalid command")
    return Event(command.key, "order/" + command.key, "Shop.OrderPlaced", command.amount)


def initialize(path):
    with closing(sqlite3.connect(path)) as db:
        db.executescript("""
            CREATE TABLE lines (id INTEGER PRIMARY KEY, amount INTEGER NOT NULL CHECK(amount > 0));
            INSERT INTO lines VALUES (1,10),(2,20);
            CREATE TABLE outbox (command TEXT UNIQUE, event TEXT PRIMARY KEY, contract TEXT, amount INTEGER);
        """)


def observe(path):
    with closing(sqlite3.connect(path)) as db:
        lines = list(map(list, db.execute("SELECT * FROM lines ORDER BY id")))
        events = [asdict(Event(*row)) for row in db.execute("SELECT * FROM outbox ORDER BY event")]
        return dict(lines=lines, outbox=events)


class Injected(Exception):
    pass


def persist(path, command, fault=None, split=None):
    event = decide(command)
    with closing(sqlite3.connect(path)) as db, db:
        db.execute("BEGIN IMMEDIATE")
        existing = db.execute("SELECT * FROM outbox WHERE command=?", (command.key,)).fetchone()
        if existing:
            if Event(*existing) != event:
                raise ValueError("conflicting retry")
            return
        steps = [
            ("delete", "DELETE FROM lines WHERE id=1", ()),
            ("insert", "INSERT INTO lines VALUES (1,?)", (event.amount,)),
            ("outbox", "INSERT INTO outbox VALUES (:command,:event,:contract,:amount)", asdict(event))
        ]
        for name, sql, params in steps:
            db.execute(sql, params)
            if split == name:
                db.commit()
                db.execute("BEGIN IMMEDIATE")
            if fault == name:
                raise Injected(name)
    if fault == "commit":
        raise Injected("lost confirmation")


def replay():
    rows = []
    command = Command("c-42", 42)
    expected = dict(lines=[[1, 42], [2, 20]], outbox=[asdict(decide(command))])
    for point, split in [("delete", None), ("insert", None), ("outbox", None), ("commit", None),
                         ("delete", "delete"), ("insert", "insert")]:
        with TemporaryDirectory() as directory:
            path = Path(directory) / "orders.db"
            initialize(path)
            before = observe(path)
            try:
                persist(path, command, point, split)
            except Injected:
                pass
            else:
                raise AssertionError("fault was not reached")
            stopped = observe(path)
            persist(path, command)
            recovered = observe(path)
            persist(path, command)
            repeated = observe(path)
            try:
                persist(path, Command(command.key, 99))
            except ValueError as error:
                if str(error) != "conflicting retry":
                    raise
            else:
                raise AssertionError("conflicting retry accepted")
            stable = recovered == expected == repeated == observe(path)
            atomic = stopped == (expected if point == "commit" else before)
            rows.append(dict(point=point, split=split, stopped=stopped, recovered=recovered,
                             stable=stable, verdict="pass" if atomic and stable else "block"))
    return rows


def compare_mq(rows):
    source = Path(__file__).resolve().parents[2] / "messaging/poc-mq03/results/evidence.json"
    mq = {r["point"]: r for r in json.loads(source.read_bytes())["rows"]}
    for point, reference in [("outbox", "outbox-inserted"), ("commit", "order-committed")]:
        local = next(r for r in rows if r["point"] == point and not r["split"])
        for here, there in [("stopped", "afterStop"), ("recovered", "afterRecovery")]:
            snapshot = local[here]
            expected = mq[reference][there]
            if (int([1, 42] in snapshot["lines"]), len(snapshot["outbox"])) != (expected["orders"], expected["outbox"]):
                raise AssertionError("MQ03 state mismatch")
    broken = next(r for r in rows if r["split"] == "insert")
    order_only = mq["order-only"]
    stopped = broken["stopped"]
    if (broken["verdict"] != order_only["status"] or
            (int([1, 42] in stopped["lines"]), len(stopped["outbox"])) !=
            (order_only["afterStop"]["orders"], order_only["afterStop"]["outbox"])):
        raise AssertionError("partial commit control missed")
