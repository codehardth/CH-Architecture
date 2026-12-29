"""SQLite access observations with simulated connection grants."""
from contextlib import closing
from pathlib import Path
import sqlite3
from survey import Trial, check

READ = 'select amount from invoices'
WRITE = 'update invoices set amount=7'
CASES = {
    'own': ('Billing', 'writer', WRITE),
    'isolated': ('Sales', 'writer', 'update orders set amount=7'),
    'shared': ('Reports', 'reader', READ),
    'read': ('Sales', 'reader', READ),
    'view': ('Sales', 'reader', 'select amount from summary'),
    'write': ('Sales', 'writer', WRITE),
    'denied': ('Sales', 'reader', WRITE),
    'other-table': ('Reports', 'reader', 'select amount from payments'),
    'shared-write': ('Reports', 'writer', WRITE),
    'unknown': ('Sales', 'reader', 'select amount from legacy')
}
OWNERS = {'invoices': 'Billing', 'orders': 'Sales', 'payments': 'Billing'}
SHARES = {('Billing', 'Reports', 'invoices', 'Reads')}
OPS = {sqlite3.SQLITE_READ: 'Reads', sqlite3.SQLITE_UPDATE: 'Writes',
       sqlite3.SQLITE_INSERT: 'Writes', sqlite3.SQLITE_DELETE: 'Writes'}


def run(folder, case):
    actor, role, sql = CASES[case]
    file = folder / (case+'.sqlite')
    t = Trial('DB05/'+case)
    # Locate policy and SQL in the replayable fixture.
    lines = Path(__file__).read_text().splitlines()
    def site(prefix):
        line = next(i for i, text in enumerate(lines, 1) if text.strip().startswith(prefix))
        return 'database/poc-db05/ownership.py', f'L{line}:1'
    for table, owner in OWNERS.items():
        t.edge('BoundedContext:'+owner, 'OwnsData', 'DatabaseTable:'+table, 'owner',
               'Confirmed', site('OWNERS ='))
    for owner, consumer, table, operation in SHARES:
        t.edge('BoundedContext:'+owner, 'SharesWith', 'BoundedContext:'+consumer,
               table+'/'+operation, 'Confirmed', site('SHARES ='))
    trace = []
    def authorize(action, table, field, db, via):
        if action in OPS and table in ('orders', 'invoices', 'payments', 'legacy'):
            op = OPS[action]
            permitted = role == 'writer' or op == 'Reads'
            trace.append((op, table, permitted, via))
            if not permitted:
                return sqlite3.SQLITE_DENY
        return sqlite3.SQLITE_OK

    with closing(sqlite3.connect(file)) as conn:
        conn.executescript('''
            create table invoices(amount integer);
            create table orders(amount integer);
            create table payments(amount integer);
            insert into payments values (1);
            create table legacy(amount integer);
            insert into invoices values (1);
            insert into orders values (1);
            insert into legacy values (1);
            create view summary as select amount from invoices;
        ''')
        conn.set_authorizer(authorize)
        try:
            rows = conn.execute(sql).fetchall()
            conn.commit()
        except sqlite3.DatabaseError as error:
            if error.sqlite_errorcode != sqlite3.SQLITE_AUTH:
                raise
            conn.rollback()
            rows = None
    denied = any(not ok for _, _, ok, _ in trace)
    check(trace and denied == (rows is None), 'grant mismatch')
    if sql.startswith('select'):
        check(rows == [(1,)], 'read not observed')
    if case == 'view':
        check(any(via == 'summary' for _, _, _, via in trace), 'missing view source')
    with closing(sqlite3.connect(file)) as fresh:
        for table in OWNERS:
            expected = 7 if sql.startswith('update '+table) and not denied else 1
            check(fresh.execute('select amount from '+table).fetchone() == (expected,), 'commit mismatch')
    for op, table, _, via in trace:
        t.edge('Method:'+actor, op, 'DatabaseTable:'+table,
               role+('/denied' if denied else '/executed')+('/'+via if via else ''),
               'Observed', site(repr(case)+':'))
        if op not in t.queries:
            t.ask(op, 'Method:'+actor, op)
    for table in {row[1] for row in trace}:
        t.ask(table, 'DatabaseTable:'+table, '<OwnsData')
        t.ask('share/'+table, 'DatabaseTable:'+table, '<OwnsData SharesWith')
    return t, actor, denied


def evaluate(trial, actor, denied):
    if denied:
        return 'denied'
    # A shortest path establishes reachability but can omit parallel grants.
    grants = {(e['from']['name'], e['to']['name'], e['origin']['detail'])
              for e in trial.edges if e['relation'] == 'SharesWith' and e['origin']['status'] == 'Confirmed'}
    result = 'clear'
    for op in ('Reads', 'Writes'):
        if op not in trial.answers:
            continue
        for table in trial.ends(op):
            owners = trial.ends(table)
            if len(owners) != 1:
                result = 'unknown'
                continue
            owner, = owners
            if actor != owner and (actor not in trial.ends('share/'+table) or
                                   (owner, actor, table+'/'+op) not in grants):
                return 'flag'
    return result
