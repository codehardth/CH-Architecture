"""Closed fixture policy, distinct from inferred context labels."""
import json
from pathlib import Path
from survey import Trial, seed, site

POLICY = Path(__file__).with_name('reviewed.json')


def prepare(data):
    t = Trial('DDD02')
    owners = {r['name']: seed(r['ns']) for r in data['types']}
    for link in data['links']:
        source, dest = link['from'], link['to']
        a, _ = owners[source]
        b, layer = owners[dest]
        if not a or not b:
            continue
        if a != b:
            t.edge('BoundedContext:'+a, 'DependsOn', 'BoundedContext:'+b, link['kind'], site=site(link))
        if link['kind'] == 'call' and link['caller'] and link['member']:
            t.edge('Method:'+link['caller'], 'Calls', 'Method:'+link['member'], dest, site=site(link))
        if layer in ('Domain', 'Contracts'):
            start = 'Method:'+link['caller'] if link['caller'] else 'Type:'+source
            end = ('Contract:' if layer == 'Contracts' else 'Type:') + dest
            t.edge(start, 'Imports', end, link['kind'], site=site(link))
    for name in ['Direct', 'Receive']:
        t.ask(name, 'Type:Shop.Billing.Application.'+name, 'Imports')
    for name in ['Run', 'Local']:
        start = 'Method:M:Shop.Billing.Application.Flow.'+name
        t.ask(name, start, 'Imports')
        t.ask((name, 'indirect'), start, 'Calls+ Imports')
    t.ask('cycle', 'BoundedContext:Shop.Billing', 'DependsOn+')
    return t, owners


def decide(t, owners, policy, origin, query):
    if not policy or origin not in policy['contexts']:
        return 'unknown'
    verdict = 'clear'
    for result in t.answers[query] + t.answers.get((query, 'indirect'), []):
        target = result['end']['name']
        dest, layer = owners[target]
        if result['review'] or dest not in policy['contexts']:
            verdict = 'unknown'
        elif dest != origin and (layer != 'Contracts' or [origin, dest, target] not in policy['contracts']):
            return 'flag'
    return verdict


def evaluate(t, owners, db):
    policy = json.loads(POLICY.read_text())
    def check(key, rules=policy):
        return decide(t, owners, rules, 'Shop.Billing', key)
    return dict(direct=check('Direct'), indirect=check('Run'), approved=check('Receive'),
                local=check('Local'), unreviewed=check('Direct', None),
                reversed=check('Receive', policy | {'contracts': [list(reversed(p[:2])) + p[2:]
                                                                for p in policy['contracts']]}),
                cycle='flag' if 'Shop.Billing' in t.ends('cycle') else 'clear',
                storage=db['write'], shared=db['shared'])
