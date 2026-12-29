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


def replay(folder, fixture, name, route, approved):
    t = Trial("DDD10/" + name)
    path = folder / (name + ".db")
    t.edge(ROOT, "Owns", LINE, "root-only fixture", "Confirmed" if approved else "Inferred")
    adapter = {"generic": "Generic", "root": "InvoiceStore", "projection": "Projection"}.get(route, "LineStore")
    repo = "Repository:" + adapter
    t.edge("Handler:Edit", "Calls", repo, route)
    access = set()

    def observe(action, table, column, database, trigger):
        if table in {"invoices", "lines"} and action in (sqlite3.SQLITE_UPDATE, sqlite3.SQLITE_READ):
            access.add(("Writes" if action == sqlite3.SQLITE_UPDATE else "Reads", table))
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
        db.set_authorizer(observe)
        with db:
            if route == "projection":
                check(db.execute("SELECT SUM(amount) FROM lines WHERE invoice=41").fetchone() == (50,), name)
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
    with closing(sqlite3.connect(path)) as db:
        revision, = db.execute("SELECT revision FROM invoices WHERE id=41").fetchone()
        amounts = [r[0] for r in db.execute("SELECT amount FROM lines ORDER BY id")]
    t.state = dict(revision=revision, amounts=amounts)
    for key, pattern in [("owner", "Calls Persists <Owns"), ("writes", "Calls Writes"),
                         ("reads", "Calls Reads"), ("target", "Calls Persists")]:
        t.ask(key, "Handler:Edit", pattern)
    return t


def assess(t):
    changed = t.state["amounts"] != [50, 80]
    if t.ends("owner") and "lines" in t.ends("writes"):
        if t.review("owner") or not all(m["path"][-1]["origin"]["status"] == "Confirmed"
                                        for m in t.answers["owner"]):
            return "review-owner"
        return "child-commit" if changed else "child-attempt"
    if t.ends("target") == {"Invoice"} and t.ends("writes") == {"invoices", "lines"} and changed:
        return "root-save" if t.state["revision"] == 2 else "review"
    if not changed and not t.ends("writes") and t.ends("reads") == {"lines"}:
        return "projection"
    return "review"
