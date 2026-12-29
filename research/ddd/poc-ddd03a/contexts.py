"""A frozen namespace baseline, an unseeded graph partition and an evidence-assisted projection."""
import argparse
from collections import Counter, defaultdict
import hashlib
import json
from pathlib import Path
import subprocess
import sys

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent/'poc-ddd03'))
from survey import cli, TOOL, LAYERS, seed, project, save, execute, diagram, report, site

DDD = HERE.parent/'poc-ddd16/bin/Release/net10.0/Ddd16.dll'


def communities(data):
    """Deterministic single-level modularity moves on distinct undirected type pairs."""
    adjacent = defaultdict(set)
    for row in data['links']:
        a, b = row['from'], row['to']
        if a != b:
            adjacent[a].add(b)
            adjacent[b].add(a)
    degree = Counter({n: len(v) for n, v in adjacent.items()})
    volume = degree.copy()
    total = sum(degree.values())
    labels = {n: n for n in adjacent}
    for _ in range(30):
        changed = False
        for n in sorted(adjacent):
            old = labels[n]
            volume[old] -= degree[n]
            weights = Counter(labels[v] for v in adjacent[n])
            def gain(c):
                return weights[c]*total - degree[n]*volume[c]
            best = max(sorted(weights), key=gain)
            if gain(best) > gain(old):
                labels[n] = best
                changed = True
            volume[labels[n]] += degree[n]
        if not changed:
            break
    return labels


def layer(ns):
    parts = ns.split('.')
    for i, part in enumerate(parts):
        if part in LAYERS or part == 'IntegrationEvents':
            return '.'.join(parts[:i]), part
    return None, None


def extract(data, ddd):
    """Reject ambiguous assembly joins. Keep inferred signals separate from owner approvals."""
    names = {r['name'] for r in data['types']}
    roots, links = set(), {}
    qualified = defaultdict(set)
    for r in ddd.get('contexts', []):
        qualified[r['type'].partition('/')[2]].add(r['type'])
    def resolve(value):
        short = value.partition('/')[2]
        return short if short in names and qualified.get(short) == {value} else None

    for r in ddd.get('rootReviews', []):
        n = resolve(r['type'])
        if n and r['status'] in ('Candidate', 'Declared', 'Inferred'):
            roots.add(n)
    for r in ddd.get('ownership', []):
        a, b = (resolve(r['link'][k]) for k in ('owner', 'child'))
        if a in roots and b and r['role'] == 'Child' and r['evidence']:
            links['child', b, a] = r['evidence'][0]
    for r in ddd.get('aggregates', []):
        for f in r['evidence']:
            if f['kind'] in ('repository', 'store'):
                a, b = resolve(f['type']), resolve(f['target'])
                if a and b in roots:
                    links['repository', a, b] = f
    return roots, links


def hybrid(data, ddd):
    rows = {r['name']: r for r in data['types']}
    layers = defaultdict(set)
    for row in rows.values():
        prefix, role = layer(row['ns'])
        if prefix and '.' in prefix:
            layers[prefix].add(role)
    paired = {p for p, roles in layers.items() if {'Domain', 'Application'} <= roles}
    anchors, kinds = {}, {}
    for name, row in rows.items():
        prefix, role = layer(row['ns'])
        ctx, kind = seed(row['ns'])
        if prefix in paired:
            ctx, kind = prefix, 'Contracts' if role == 'IntegrationEvents' else role
        anchors[name], kinds[name] = ctx, kind
    roots, signals = extract(data, ddd)
    votes = defaultdict(set)
    conflicts = set()
    for (_, n, owner) in signals:
        if anchors[owner]:
            votes[n].add(anchors[owner])
    propagated = {}
    for n, choices in votes.items():
        if len(choices) != 1 or anchors[n] and anchors[n] not in choices:
            conflicts.add(n)
        elif not anchors[n] and kinds[n] in ('Application', 'Domain'):
            propagated[n] = next(iter(choices))
    anchors.update(propagated)
    # Never propagate along an arbitrary call. Only recorded, unique ownership or storage can fill a gap.
    def resolve(row):
        n = row['name']
        return anchors[n], kinds[n]
    trial, seeds, support = project(data, 'survey', resolve)
    candidates = {ctx for ctx, key in trial.queries if key == 'depends'}
    assigned = {n: a for n, a in anchors.items() if a in candidates}
    counts = defaultdict(Counter)
    for n in propagated:
        if n in assigned:
            counts[assigned[n]]['propagatedTypes'] += 1
    for n in sorted(roots & assigned.keys()):
        ctx = assigned[n]
        counts[ctx]['roots'] += 1
        trial.edge('BoundedContext:'+ctx, 'Contains', 'AggregateRoot:'+n, 'DDD16 proposal',
                   'Inferred', site(rows[n]))
    for (kind, n, owner), evidence in sorted(signals.items()):
        if owner not in assigned or n in conflicts or assigned.get(n) != assigned[owner]:
            continue
        counts[assigned[owner]][kind] += 1
        a, relation, b = (('AggregateRoot:'+owner, 'Owns', 'Entity:'+n) if kind == 'child'
                          else ('Repository:'+n, 'Persists', 'AggregateRoot:'+owner))
        trial.edge(a, relation, b, kind, 'Inferred', site(evidence))
    clusters = communities(data)
    cluster_counts = defaultdict(Counter)
    for n, ctx in assigned.items():
        if n in clusters:
            cluster_counts[clusters[n]][ctx] += 1
    mixed = {c for c, weights in cluster_counts.items() if len(weights) > 1}
    for n, ctx in assigned.items():
        if n in clusters and len(cluster_counts[clusters[n]]) == 1 and cluster_counts[clusters[n]][ctx] >= 2:
            counts[ctx]['cohesiveTypes'] += 1
        if clusters.get(n) in mixed:
            counts[ctx]['mixedClusterTypes'] += 1
        if n in conflicts:
            counts[ctx]['conflictingTypes'] += 1
    evidence = {}
    direct = {(ctx, kinds[n]) for n, ctx in assigned.items() if n not in propagated}
    for ctx in sorted(candidates):
        row = counts[ctx]
        level = ('conflict' if row['conflictingTypes'] else 'corroborated'
                 if row['roots'] and (row['child'] or row['repository']) else 'namespace')
        # Signal strength describes evidence, never probability or automatic approval.
        # A layer is inferred when no type reached it through its own namespace.
        inferred = [kind for kind in ('Domain', 'Application') if (ctx, kind) not in direct]
        if inferred and level != 'conflict':
            level = 'inferred-layer'
        elif level == 'corroborated' and row['cohesiveTypes']:
            level = 'graph-and-domain'
        evidence[ctx] = dict(row, support=level, inferredLayers=inferred, decision='review')
    return (trial, seeds, support), assigned, clusters, dict(evidence=evidence, conflicts=sorted(conflicts),
        propagated=propagated, rootProposals=len(roots), ownershipAndStoreLinks=len(signals))


def analyze(data, ddd, folder):
    base, seeds, _ = project(data, 'survey')
    baseline = {ctx for ctx, key in base.queries if key == 'depends'}
    namespace = {r['name']: seed(r['ns'])[0] for r in data['types'] if seed(r['ns'])[0] in baseline}
    projection, assigned, clusters, audit = hybrid(data, ddd)
    partitions = {'namespace': namespace, 'graph': clusters, 'hybrid': assigned}
    groups = {k: dict(types=len(v), groups=len(set(v.values()))) for k, v in partitions.items()}
    save(folder/'partitions.json', partitions)
    trial = projection[0]
    revision = hashlib.sha256(json.dumps([data, ddd], sort_keys=True).encode()).hexdigest()
    stats = execute([trial], folder, 'source-survey', revision) if trial.nodes else None
    summary = report(*projection)
    save(folder/'map.json', dict(summary, graph=stats, partitions=groups, **audit))
    (folder/'map.mmd').write_text(diagram(summary))
    return groups


def read_ddd(root, path, out):
    if not path:
        return {}
    doc = json.loads(path.read_bytes())
    if Path(doc['root']).resolve() != root:
        raise ValueError('manifest belongs to another checkout')
    # Only use build metadata. Discard target layer labels and never load an architecture policy.
    projects = [dict(p, layer='input') for p in doc['projects']
                if p['name'].split('.')[-1] in ('Domain', 'Application', 'Contracts')]
    if not projects or any(not p['build'] or any(not Path(f).resolve().is_relative_to(root)
                                                  for f in p['files']) for p in projects):
        raise ValueError('incomplete or out-of-scope DDD input')
    manifest = save(out/'binding.json', dict(root=str(root), projects=projects))
    output = json.loads(subprocess.check_output(['dotnet', DDD, manifest], timeout=600))
    if not output['coverage'] or any(r['errors'] or not r['scanned'] for r in output['coverage']):
        raise ValueError('invalid semantic coverage')
    save(out/'ddd.json', output)
    return output


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('source', type=Path)
    parser.add_argument('output', type=Path)
    source = parser.add_mutually_exclusive_group()
    source.add_argument('--capture', type=Path)
    source.add_argument('--trusted-solution', action='store_true',
                        help='evaluate and build the only solution in this trusted checkout via 14O')
    args = parser.parse_args()
    folder = args.output.resolve()
    folder.mkdir(parents=True, exist_ok=False)
    root = args.source.resolve()
    if args.trusted_solution:
        solutions = list(root.glob('*.sln'))
        if len(solutions) != 1:
            parser.error('expected one solution at source root')
        subprocess.run([sys.executable, '-B', HERE.parents[1]/'fcis/poc-14o/solution.py',
                        solutions[0], folder/'capture'], check=True, stdout=sys.stderr)
        args.capture = folder/'capture/manifest.json'
    data = cli(TOOL, 'scan', root)
    save(folder/'source.json', data)
    print(json.dumps(analyze(data, read_ddd(root, args.capture, folder), folder)))
