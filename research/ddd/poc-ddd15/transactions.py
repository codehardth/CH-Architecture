"""Use SQLite triggers to record only writes that survive commit, including recovery."""
from contextlib import closing
import sqlite3
from study import Trial, check

ROOTS = {"invoice": "Invoice", "customer": "Customer"}


def connect(path, tx):
    db = sqlite3.connect(path)
    # Allocate the connection identity before tracing any business transaction.
    # Row IDs restart in each isolated trial, keeping repeated snapshots stable.
    with db:
        instance = db.execute("INSERT INTO connections DEFAULT VALUES").lastrowid
    ordinal = 0

    def trace(statement):
        nonlocal ordinal
        if statement.strip().upper().startswith("BEGIN"):
            ordinal += 1

    db.set_trace_callback(trace)
    db.create_function("tx", 0, lambda: f"{tx}/{instance}/{ordinal}")
    return db


def initialize(path):
    with closing(sqlite3.connect(path)) as db:
        db.executescript("""
            CREATE TABLE connections(id INTEGER PRIMARY KEY);
            CREATE TABLE invoice(id PRIMARY KEY, revision, amount);
            CREATE TABLE customer(id PRIMARY KEY, used);
            CREATE TABLE pending(command PRIMARY KEY, amount);
            CREATE TABLE applied(command PRIMARY KEY);
            CREATE TABLE audit(txid, root);
            INSERT INTO invoice VALUES(41,1,50);
            INSERT INTO customer VALUES(7,0);
            CREATE TRIGGER invoice_log AFTER UPDATE ON invoice
                BEGIN INSERT INTO audit VALUES(tx(),'invoice'); END;
            CREATE TRIGGER customer_log AFTER UPDATE ON customer
                BEGIN INSERT INTO audit VALUES(tx(),'customer'); END;
        """)


def observe(path):
    with closing(sqlite3.connect(path)) as db:
        rev, amount = db.execute("SELECT revision,amount FROM invoice").fetchone()
        used, = db.execute("SELECT used FROM customer").fetchone()
        pending = db.execute("SELECT count(*) FROM pending").fetchone()[0]
        return [rev, amount, used, pending]


def apply_credit(db, key, amount):
    if db.execute("INSERT OR IGNORE INTO applied VALUES(?)", (key,)).rowcount:
        db.execute("UPDATE customer SET used=used+? WHERE id=7", (amount,))


def capture(t, path, stop, **extra):
    with closing(sqlite3.connect(path)) as db:
        audit = db.execute("SELECT txid, root FROM audit ORDER BY rowid").fetchall()
    t.state = dict(stopped=stop, final=observe(path), **extra)
    check(all(not tx.endswith("/0") for tx, _ in audit), "write outside captured transaction")
    t.tx = list(dict.fromkeys(tx for tx, _ in audit))
    for tx, root in audit:
        operation = "Method:" + tx + "/" + root
        t.edge(operation, "PartOfTransaction", "Transaction:" + tx, "committed trigger")
        t.edge(operation, "Mutates", "AggregateRoot:" + ROOTS[root], "committed trigger")
    for tx in t.tx:
        t.ask(tx, "Transaction:" + tx, "<PartOfTransaction Mutates")
    return t


def replay(folder, fixture, name, policy, fault=None):
    t = Trial("DDD15/" + name)
    t.policy = policy
    path = folder / (name + ".db")
    initialize(path)

    draft, edit = fixture["draft"], fixture["edited"]

    def execute(tx, interrupt=None):
        with closing(connect(path, tx)) as db, db:
            changed = db.execute("UPDATE invoice SET revision=:revision, amount=:amount "
                                 "WHERE id=:id AND revision=:expected",
                                 edit | {"expected": draft["revision"]}).rowcount
            if interrupt == "rollback":
                db.rollback()
                return
            if interrupt in ("split", "reconnect"):
                return  # deliberately commit the invoice without credit or a durable handoff
            if interrupt == "two-commits":
                db.commit()
            if policy == "workflow" and changed and fault != "joint":
                db.execute("INSERT INTO pending VALUES('edit',?)", (edit["amount"],))
            elif policy == "atomic" or fault == "joint":
                apply_credit(db, "edit", edit["amount"])

    execute("first", fault)
    if fault == "reconnect":
        with closing(connect(path, "first")) as db, db:
            apply_credit(db, "edit", edit["amount"])
    stop = observe(path)
    if fault in ("rollback", "split"):
        execute("retry")
    if policy == "workflow" and fault != "joint":
        for tx in ("worker-fault", "worker", "redelivery"):
            with closing(connect(path, tx)) as db, db:
                row = db.execute("SELECT command,amount FROM pending").fetchone()
                if row:
                    apply_credit(db, *row)
                    if tx == "worker-fault":
                        db.rollback()
                        check(observe(path) == stop, "worker failed after partial commit")
                    else:
                        db.execute("DELETE FROM pending")
                elif tx == "redelivery":
                    apply_credit(db, "edit", edit["amount"])
    return capture(t, path, stop)


def stale_writer(folder, guarded):
    name = "guarded" if guarded else "unguarded"
    t = Trial("DDD15/" + name)
    t.policy = "optimistic"
    path = folder / (name + ".db")
    initialize(path)
    # Two readers see the same revision. Serialize the competing writes deterministically.
    with closing(connect(path, "a")) as a, closing(connect(path, "b")) as b:
        revisions = [db.execute("SELECT revision FROM invoice").fetchone()[0] for db in (a, b)]
        check(revisions == [1, 1], "expected two stale readers")
        with a:
            a.execute("UPDATE invoice SET revision=revision+1,amount=60 WHERE revision=?", revisions[:1])
        stop = observe(path)
        with b:
            sql = "UPDATE invoice SET revision=revision+1,amount=70 WHERE id=41"
            stale = b.execute(sql + " AND revision=?", revisions[1:]) if guarded else b.execute(sql)
    return capture(t, path, stop, staleWrites=stale.rowcount)


def assess(t):
    groups = [t.ends(tx) for tx in t.tx]
    s = t.state
    s["commits"] = [sorted(g) for g in groups]
    one, both = {"Invoice"}, {"Invoice", "Customer"}
    if t.policy == "optimistic":
        return "stale-rejected" if groups == [one] and not s["staleWrites"] and s["final"] == s["stopped"] else "lost-update"
    if t.policy == "single":
        return "single" if groups == [one] and s["final"][2] == 0 else "extra-root"
    if t.policy == "atomic":
        if groups != [both] or s["stopped"] not in ([1, 50, 0, 0], [2, 60, 60, 0]):
            return "partial-commit"
        return "atomic" if s["final"] == [2, 60, 60, 0] else "incomplete"
    if both in groups:
        return "unapproved-joint"
    if groups == [one, {"Customer"}] and s["stopped"] == [2, 60, 0, 1] and s["final"] == [2, 60, 60, 0]:
        return "recovered"
    return "incomplete"
