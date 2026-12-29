"""Observe repository calls, effective SQLite access and committed rows separately."""
from contextlib import closing
import sqlite3
from study import Trial, check

ROOT = "AggregateRoot:Invoice"
LINE = "Entity:Line"


def save_line(db, row):
    db.execute("UPDATE lines SET amount=:amount WHERE id=1 AND invoice=:id", row)


def save_invoice(db, row):
    db.execute("UPDATE invoices SET revision=:revision WHERE id=:id", row)
    save_line(db, row)


def generic_save(db, key, row):
    # An adapter can hide which table is being updated behind one Save operation.
    adapters = {ROOT: save_invoice, LINE: save_line}
    adapters[key](db, row)


def snapshot(path):
    with closing(sqlite3.connect(path)) as db:
        return (db.execute("SELECT id,revision FROM invoices ORDER BY id").fetchall(),
                db.execute("SELECT id,invoice,amount FROM lines ORDER BY id").fetchall())


def replay(folder, fixture, name, route, approved, fault=None):
    t = Trial("DDD10/" + name)
    path = folder / (name + ".db")
    t.edge(ROOT, "Owns", LINE, "root-only fixture", "Confirmed" if approved else "Inferred")
    adapter = {"generic": "Generic", "root": "InvoiceStore", "projection": "Projection"}.get(route, "LineStore")
    repo = "Repository:" + adapter
    t.edge("Handler:Edit", "Calls", repo, route)
    access = set()

    def observe(action, table, column, database, trigger):
        if table in {"invoices", "lines"}:
            if action in (sqlite3.SQLITE_INSERT, sqlite3.SQLITE_UPDATE, sqlite3.SQLITE_DELETE):
                access.add(("Writes", table))
            elif action == sqlite3.SQLITE_READ:
                access.add(("Reads", table))
        return sqlite3.SQLITE_OK

    with closing(sqlite3.connect(path)) as db:
        db.executescript("""
            CREATE TABLE invoices(id INTEGER PRIMARY KEY, revision INTEGER);
            CREATE TABLE lines(id INTEGER PRIMARY KEY, invoice INTEGER, amount INTEGER);
            INSERT INTO lines VALUES (2,42,80);
        """)
        with db:
            db.execute("INSERT INTO invoices VALUES (:id,:revision)", fixture["draft"])
            db.execute("INSERT INTO lines VALUES (1,:id,:amount)", fixture["draft"])
        t.before = snapshot(path)
        db.set_authorizer(observe)
        with db:
            if route == "projection":
                check(db.execute("SELECT SUM(amount) FROM lines WHERE invoice=41").fetchone() == (50,), name)
                if fault == "insert":
                    db.execute("INSERT INTO invoices VALUES (99,1)")
                elif fault == "delete":
                    db.execute("DELETE FROM lines WHERE id=2")
            else:
                target = ROOT if route == "root" else LINE
                if route == "root":
                    save_invoice(db, fixture["edited"])
                elif route == "generic":
                    generic_save(db, target, fixture["edited"])
                else:
                    save_line(db, fixture["edited"])
                t.edge(repo, "Persists", target, "save requested")
                if route == "rollback":
                    db.rollback()
    for relation, table in sorted(access):
        t.edge(repo, relation, "DatabaseTable:" + table, "SQLite authorization")
    t.after = snapshot(path)
    invoices, lines = t.after
    t.state = dict(revision=dict(invoices).get(41), amounts=[row[2] for row in lines])
    for key, pattern in [("owner", "Calls Persists <Owns"), ("writes", "Calls Writes"),
                         ("reads", "Calls Reads"), ("target", "Calls Persists")]:
        t.ask(key, "Handler:Edit", pattern)
    return t


def assess(t):
    if not t.ends("target"):
        if t.ends("writes") or t.after != t.before:
            t.state["writes"] = sorted(t.ends("writes"))
            t.state["invoiceIds"] = [row[0] for row in t.after[0]]
            return "projection-write"
        return "projection" if t.ends("reads") == {"lines"} else "review"
    changed = t.after[1] != t.before[1]
    if t.ends("owner") and "lines" in t.ends("writes"):
        if t.review("owner") or not all(m["path"][-1]["origin"]["status"] == "Confirmed"
                                        for m in t.answers["owner"]):
            return "review-owner"
        return "child-commit" if changed else "child-attempt"
    if t.ends("target") == {"Invoice"} and t.ends("writes") == {"invoices", "lines"} and changed:
        return "root-save" if t.state["revision"] == 2 else "review"
    return "review"
