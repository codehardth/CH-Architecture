"""Candidate map from a source directory. No project config or reviewed labels."""
import argparse
import hashlib
import json
from collections import Counter, defaultdict
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT.parent / 'poc-ddd10'))
from study import GRAPH, Trial, cli, check, save

TOOL = ROOT / 'bin/Release/net10.0/Strategic.dll'
LAYERS = {'Domain', 'Application', 'Contracts', 'Adapters'}
TECHNICAL = {'Common', 'Shared', 'Entities', 'Models', 'Primitives', 'Interfaces',
             'Enums', 'ValueObjects', 'Abstractions', 'Infrastructure', 'Services'} | LAYERS


def seed(ns):
    parts = ns.split('.')
    for i, layer in enumerate(parts):
        if layer not in LAYERS:
            continue
        # Both Company.Sales.Domain and Company.Domain.Sales are common.
        if i >= 2 and (i == len(parts) - 1 or parts[i+1] in TECHNICAL):
            key = parts[:i]
        elif i + 1 < len(parts):
            key = parts[:i] + [parts[i+1]]
        else:
            return None, layer
        return (None if key[-1] in TECHNICAL else '.'.join(key)), layer
    return None, None


def site(row):
    return row['file'], f"L{row['line']}:{row.get('column', 1)}"


def project(data, scope, resolve=None):
    trial = Trial(scope)
    seeds = defaultdict(Counter)
    assignment = {}
    for row in data['types']:
        ctx, layer = seed(row['ns']) if resolve is None else resolve(row)
        if ctx:
            seeds[ctx][layer] += 1
            assignment[row['name']] = (ctx, layer)
    candidates = {key for key, counts in seeds.items() if counts['Domain'] and counts['Application']}
    support = Counter()
    # Resolve the symbol before creating an edge. A same-named type in another root is distinct.
    for row in data['types']:
        name = row['name']
        ctx, layer = assignment.get(name, (None, None))
        if ctx in candidates:
            if layer == 'Contracts':
                trial.edge('BoundedContext:'+ctx, 'Exposes', 'Contract:'+name, 'contract declaration',
                           'Inferred', site(row))
            else:
                trial.edge('BoundedContext:'+ctx, 'Contains', 'Type:'+name, layer, 'Inferred', site(row))
    for link in data['links']:
        a, layer = assignment.get(link['from'], (None, None))
        b, target = assignment.get(link['to'], (None, None))
        if a not in candidates or b not in candidates or a == b:
            continue
        source, dest = 'BoundedContext:'+a, 'BoundedContext:'+b
        detail = f"{link['kind']} {link['from']} -> {link['to']}"
        trial.edge(source, 'DependsOn', dest, detail, 'Inferred', site(link))
        support[a, b, link['kind']] += 1
        if target == 'Contracts':
            trial.edge(source, 'Consumes', 'Contract:'+link['to'], detail, 'Inferred', site(link))
            trial.edge(dest, 'UpstreamOf', source, detail, 'Inferred', site(link))
    for key in sorted(candidates):
        for label, path in [('depends', 'DependsOn'), ('contracts', 'Exposes <Consumes'),
                            ('upstream', 'UpstreamOf'), ('cycles', 'DependsOn+')]:
            trial.ask((key, label), 'BoundedContext:'+key, path)
    return trial, seeds, support


def execute(trials, folder, dataset, revision, complete=False):
    check(len({t.scope for t in trials}) == len(trials), 'duplicate scope')
    doc = dict(dataset=dataset, revision=revision, complete=complete,
               nodes=[n for t in trials for n in t.nodes.values()], edges=[e for t in trials for e in t.edges])
    packed = cli(GRAPH, 'pack', save(folder/'facts.json', doc))
    saved = save(folder/'snapshot.json', packed)
    graph = cli(GRAPH, 'unpack', saved)
    check(graph == packed['graph'], 'reload mismatch')
    keys = [(t, k) for t in trials for k in t.queries]
    result = cli(GRAPH, 'query', saved, save(folder/'queries.json', [t.queries[k] for t, k in keys]))
    check(result['sha256'] == packed['sha256'] and result['complete'] == complete, 'graph mismatch')
    for (trial, key), row in zip(keys, result['results'], strict=True):
        check(not row['truncated'] and row['query'] == trial.queries[key], 'truncated or wrong query')
        trial.answers[key] = row['matches']
    save(folder/'witnesses.json', result)
    return dict(nodes=len(graph['nodes']), edges=len(graph['edges']), queries=len(keys))


def report(trial, seeds, support):
    candidates = sorted(k for k, label in trial.queries if label == 'depends')
    relationships = []
    for ctx in candidates:
        check(trial.ends((ctx, 'upstream')) == trial.ends((ctx, 'contracts')), 'missing contract witness')
        for target in sorted(trial.ends((ctx, 'depends'))):
            via = sorted(e['to']['name'] for e in trial.edges
                         if e['relation'] == 'Consumes' and e['from']['name'] == ctx and any(
                             p['relation'] == 'Exposes' and p['to'] == e['to'] and p['from']['name'] == target
                             for p in trial.edges))
            relationships.append(dict(consumer=ctx, provider=target, contracts=sorted(set(via)),
                                      pattern='unknown', status='review', **{
                                          k: support[ctx, target, k] for k in ('signature', 'call', 'member')}))
    return dict(candidates={c: seeds[c] for c in candidates},
                unresolved={c: seeds[c] for c in sorted(seeds) if c not in candidates},
                cycles=[c for c in candidates if c in trial.ends((c, 'cycles'))], dependencies=relationships)


def diagram(summary):
    """Only static dependencies. Do not draw an organizational relationship."""
    names = {k: f'c{i}' for i, k in enumerate(summary['candidates'])}
    lines = ['flowchart TD']
    for k, key in names.items():
        lines.append(f'    {key}["{k}"]')
    for dep in summary['dependencies']:
        a, b = names[dep['consumer']], names[dep['provider']]
        label = 'uses contract' if dep['contracts'] else 'depends on'
        lines.append(f'    {a} -.->|"{label}"| {b}')
        for contract in dep['contracts']:
            lines.append(f'    {b} -->|"upstream via {contract}"| {a}')
    return '\n'.join(lines)+'\n'


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('source', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    # The graph CLI runs from the Phase 5 helper's working directory.
    args.output = args.output.resolve()
    args.output.mkdir(parents=True, exist_ok=False)
    data = cli(TOOL, 'scan', args.source.resolve())
    save(args.output/'source.json', data)
    trial, seeds, support = project(data, 'survey')
    revision = hashlib.sha256(json.dumps(data, sort_keys=True).encode()).hexdigest()
    stats = execute([trial], args.output, 'source-survey', revision) if trial.nodes else None
    summary = report(trial, seeds, support)
    save(args.output/'map.json', dict(graph=stats, **summary,
         inventory={k: v for k, v in data.items() if k not in ('types', 'links')},
         declarations=len(data['types']), references=len(data['links'])))
    (args.output/'map.mmd').write_text(diagram(summary))
