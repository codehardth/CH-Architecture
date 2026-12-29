"""Compare validated GRAPH03 snapshots. Output retains private source witnesses."""
import argparse
from collections import defaultdict, deque
import json
from pathlib import Path
import subprocess

CLI = Path(__file__).resolve().parents[1]/'poc-graph01/bin/Release/net10.0/Graph.dll'


def graph(*args):
    return json.loads(subprocess.check_output(['dotnet', CLI, *args], timeout=240))


def key(n):
    return n['kind'], n['scope'], n['name']


def identity(e):
    # These relations carry additional policy meaning in Detail.
    qualifier = e['origin']['detail'] if e['relation'] in ('SharesWith', 'UsesTerm', 'Owns') else ''
    return key(e['from']), e['relation'], key(e['to']), qualifier


def owner(n):
    # GRAPH04 scopes each symbol to its project.
    return n[2] if n[0] == 'Project' else n[1]


def broken(snapshot):
    """Projects that GRAPH04 parsed with syntax errors. Other producers have no such file."""
    file = snapshot.parent/'coverage.json'
    if not file.exists():
        return set()
    return {name for name, row in json.loads(file.read_bytes()).items() if row['syntaxErrors']}


def weak(e):
    return e['origin']['status'] in ('Unresolved', 'Inferred')


def paths(edges):
    """Reverse BFS, one shortest witness per caller, effect and evidence class."""
    callers, by_effect = defaultdict(list), defaultdict(list)
    for e in edges:
        if e['relation'] == 'Calls':
            callers[key(e['to'])].append(e)
        if e['relation'] == 'HasEffect':
            by_effect[key(e['to'])].append(e)
    results = {}
    for end, direct in by_effect.items():
        queue = deque((key(e['from']), weak(e), [e]) for e in direct)
        visited = set()
        while queue:
            node, review, suffix = queue.popleft()
            if (node, review) in visited:
                continue
            visited.add((node, review))
            results[node, end, review] = suffix
            for e in callers[node]:
                queue.append((key(e['from']), review or weak(e), [e, *suffix]))
    return results


def compare(before, after, unreadable=frozenset()):
    if before['dataset'] != after['dataset']:
        raise ValueError('different datasets')
    if before['revision'] == after['revision'] and before != after:
        raise ValueError('different facts for one revision')
    complete = before['complete'] and after['complete']
    changes = []

    def record(kind, name, old, new, scopes, review=False):
        confidence = 'syntax-error' if scopes & unreadable else 'coverage-gap' if not complete else 'review' if review else 'observed'
        changes.append(dict(change=kind, key=name, before=old, after=new, status=confidence))

    a, b = ({key(n) for n in doc['nodes']} for doc in (before, after))
    for n in sorted(a ^ b):
        record('node-added' if n in b else 'node-removed', n, n in a, n in b, {owner(n)}, True)
    left, right = defaultdict(list), defaultdict(list)
    for doc, groups in [(before, left), (after, right)]:
        for edge in doc['edges']:
            groups[identity(edge)].append(edge['origin'])
    for name in sorted(left.keys() | right.keys()):
        old, new = left[name], right[name]
        if old == new:
            continue
        def evidence(rows):
            return sorted((r['source'], r['status'], r['detail']) for r in rows)
        if not old or not new:
            kind = 'added' if new else 'removed'
        elif evidence(old) == evidence(new):
            kind = 'location-only'
        else:
            kind = 'evidence-changed'
        record(kind, name, old, new, {owner(name[0])}, any(r['status'] in ('Unresolved', 'Inferred') for r in old+new))

    x, y = (paths(d['edges']) for d in (before, after))
    for name in sorted(x.keys() | y.keys()):
        old, new = x.get(name, []), y.get(name, [])
        if list(map(identity, old)) == list(map(identity, new)):
            continue
        kind = 'rerouted' if old and new else 'added' if new else 'removed'
        record('effect-'+kind, name, old, new, {owner(key(e['from'])) for e in old+new}, name[2])
    return dict(dataset=before['dataset'], base=before['revision'], head=after['revision'],
                coverage=[before['complete'], after['complete']],
                syntaxErrors=sorted(unreadable), changes=changes)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('base', type=Path)
    parser.add_argument('head', type=Path)
    args = parser.parse_args()
    print(json.dumps(compare(graph('unpack', args.base), graph('unpack', args.head),
                             broken(args.base) | broken(args.head)), indent=2))
