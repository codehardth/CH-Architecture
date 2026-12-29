"""Exercise semantic drift, incomplete coverage and changes in shortest effect witnesses."""
from pathlib import Path
from tempfile import TemporaryDirectory
import json
from evolution import graph, compare


def example(change, complete=True):
    nodes = {}
    edges = []
    def add(label):
        kind, name = label.split(':')
        return nodes.setdefault(label, dict(kind=kind, name=name, scope='sample'))
    def link(a, rel, b, status='Observed', where='L1:1', detail='call'):
        edges.append({'from': add(a), 'to': add(b), 'relation': rel,
                      'origin': dict(file='Api.cs', locator=where, status=status, source='test', detail=detail)})
    link('Method:Enter', 'Calls', 'Method:Save', where='L2:1' if change else 'L1:1')
    link('Method:Save', 'Calls', 'Method:Enter')
    link('Method:Save', 'PartOfTransaction', 'Transaction:'+('B' if change else 'A'))
    link('AggregateRoot:'+('Basket' if change else 'Order'), 'Owns', 'Entity:Line')
    link('Method:Enter', 'HasEffect', 'Effect:clock', 'Inferred' if change else 'Observed')
    link('Method:Save', 'HasEffect', 'Effect:io')
    if change:
        link('Method:Outside', 'Calls', 'Method:Save', 'Inferred')
        link('BoundedContext:Billing', 'DependsOn', 'BoundedContext:Orders', 'Inferred')
        link('Method:Enter', 'HasEffect', 'Effect:io')
    return dict(nodes=list(nodes.values()), edges=edges, complete=complete, dataset='changes',
                revision='after' if change else 'before')


def require(test):
    if not test:
        raise AssertionError('unexpected change set')


def reload(folder, doc):
    f = folder/'input.json'
    f.write_text(json.dumps(doc))
    packed = graph('pack', f)
    f.write_text(json.dumps(packed))
    return graph('unpack', f)


with TemporaryDirectory() as temp:
    folder = Path(temp)
    a, b = [reload(folder, example(flag)) for flag in (False, True)]
    require(not compare(a, a)['changes'])
    changes = compare(a, b)['changes']
    def count(kind, relation, status):
        return sum(c['change'] == kind and c['key'][1] == relation and c['status'] == status for c in changes)
    for rel in ('Owns', 'PartOfTransaction'):
        for category in ('added', 'removed'):
            require(count(category, rel, 'observed') == 1)
    require(count('location-only', 'Calls', 'observed') == 1)
    require(count('evidence-changed', 'HasEffect', 'review') == 1)
    require(count('added', 'DependsOn', 'review') == 1)
    require(any(c['change'] == 'effect-rerouted' and c['key'][0][2] == 'Enter' for c in changes))
    require(any(c['change'] == 'effect-added' and c['status'] == 'review'
                and c['key'][0][2] == 'Outside' and len(c['after']) == 2 for c in changes))
    require(all(c['status'] == 'coverage-gap' for c in compare(b, a | {'complete': False})['changes']))
    for bad in (b | {'dataset': 'unrelated'}, b | {'revision': a['revision']}):
        try:
            compare(a, bad)
        except ValueError:
            continue
        raise AssertionError('invalid comparison accepted')
    print('GRAPH05 passed', len(changes), 'changes including nodes and path evidence')
