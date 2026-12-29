"""One isolated invoice per database. Read back actual commits on a new connection."""
from contextlib import closing
import sqlite3


class Interrupt(Exception):
    pass


class Repository:
    def __init__(self, path):
        self.path = path
        self.calls = []
        with closing(sqlite3.connect(path)) as db:
            db.executescript("""
                CREATE TABLE invoices(id INTEGER PRIMARY KEY, period INTEGER, amount INTEGER,
                                      stage TEXT, revision INTEGER);
                CREATE TABLE outbox(key TEXT PRIMARY KEY, invoice INTEGER, revision INTEGER);
            """)

    def snapshot(self):
        with closing(sqlite3.connect(self.path)) as db:
            db.row_factory = sqlite3.Row
            invoices = [dict(row) for row in db.execute("SELECT * FROM invoices ORDER BY id")]
            events = [dict(row) for row in db.execute("SELECT * FROM outbox ORDER BY revision")]
            return dict(invoices=invoices, events=events)

    def execute(self, decide, cmd, *, fault=False):
        self.calls = ["load"]
        state = self.snapshot()
        current = state["invoices"][0] if state["invoices"] else None
        decision = decide(current, cmd)
        row = decision["save"]
        if row is None:
            return decision["reason"]
        try:
            with closing(sqlite3.connect(self.path)) as db, db:
                self.calls.append("save")
                db.execute("INSERT OR REPLACE INTO invoices VALUES (:id,:period,:amount,:stage,:revision)", row)
                if fault:
                    raise Interrupt
                self.calls.append("enqueue")
                db.execute("INSERT INTO outbox VALUES (?,?,?)", (decision["key"], row["id"], row["revision"]))
        except Interrupt:
            return "interrupted"
        return decision["reason"]
