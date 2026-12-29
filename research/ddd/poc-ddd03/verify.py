"""Replay each POC in a separate process and compare independent labels."""
import argparse
import copy
import json
from pathlib import Path
import resource
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import time

from survey import ROOT, TOOL, GRAPH, cli, project, execute, report, check, save, seed, diagram

for folder in (ROOT.parent/'poc-ddd02', ROOT.parent/'poc-ddd04', ROOT.parent/'poc-ddd05',
               ROOT.parents[1]/'database/poc-db05'):
    sys.path.insert(0, str(folder))
import acl
import boundaries
import language
import ownership

LABELS = {
    'DDD03': {'contract': 'flag', 'reverse': 'clear', 'producer-moved': 'flag',
              'consumer-moved': 'flag', 'without-contract': 'clear', 'single-layer': 'unknown'},
    'DDD02': {'direct': 'flag', 'indirect': 'flag', 'approved': 'clear', 'local': 'clear',
              'unreviewed': 'unknown', 'reversed': 'flag', 'cycle': 'flag', 'storage': 'flag', 'shared': 'clear'},
    'DDD05': {'Raw': 'flag', 'RawStatus': 'flag', 'Leak': 'flag', 'Accepted': 'clear',
              'translation': 'clear', 'new-code': 'unknown'},
    'DB05': {'own': 'clear', 'isolated': 'clear', 'shared': 'clear', 'read': 'flag',
             'view': 'flag', 'other-table': 'flag', 'write': 'flag', 'denied': 'denied', 'shared-write': 'flag', 'unknown': 'unknown'},
    'DDD04': {'Billing.OpenAccount': 'clear', 'Billing.AccountClosed': 'flag', 'Billing.Invoice': 'clear',
              'Access.Account': 'clear', 'Billing.Account': 'flag', 'Billing.PayInvoice': 'flag',
              'Billing.CreditIssued': 'unknown', 'Access.LockAccount': 'unknown'}
}


def source(folder, change='base'):
    fixture = folder/change
    fixture.mkdir()
    shutil.copy(ROOT.parent/'poc-ddd05/Mapping.cs', fixture)
    text = (ROOT/'fixtures/Shop.cs').read_text()
    if change == 'producer':
        text = text.replace('Shop.Sales.Contracts', 'Shop.Shipping.Contracts').replace(
            'Submit(Shop.Shipping.Contracts.Submitted Value)', 'Submit(int Id)')
    if change in ('consumer', 'removed'):
        text = text.replace('Receive(Shop.Sales.Contracts.Submitted Value)', 'Receive(int Id)')
        if change == 'consumer':
            text = text.replace('Ship(int Id)', 'Ship(Shop.Sales.Contracts.Submitted Value)')
    (fixture/'Shop.cs').write_text(text)
    data = cli(TOOL, 'scan', fixture)
    check(not any(data[k] for k in ('syntaxErrors', 'unresolved', 'skipped')), 'incomplete fixture')
    return data


def codec(folder):
    snapshot = json.loads((folder/'snapshot.json').read_text())
    graph = snapshot['graph']
    legacy = cli(GRAPH, 'pack', save(folder/'legacy.json', graph | {'edges': [], 'nodes': [
        dict(kind='Project', scope='other', name='Inventory')]}))
    check(legacy['schema'].endswith('/1') and snapshot['schema'].endswith('/2'), 'wrong schema')
    joined = cli(GRAPH, 'join', save(folder/'v1.json', legacy), folder/'snapshot.json')
    check(joined['schema'] == snapshot['schema'] and len(joined['graph']['nodes']) == len(graph['nodes'])+1,
          'mixed join')
    invalid = copy.deepcopy(graph)
    invalid['edges'][0]['relation'] = 'Translates'
    for op, doc in [('unpack', snapshot | {'schema': legacy['schema']}), ('pack', invalid)]:
        result = subprocess.run(['dotnet', GRAPH, op, save(folder/'bad.json', doc)], capture_output=True)
        check(result.returncode == 2, 'accepted invalid graph')


def mapping(folder):
    scans = {key: project(source(folder, key), 'DDD03/'+key)
             for key in ('base', 'producer', 'consumer', 'removed')}
    stats = execute([v[0] for v in scans.values()], folder, 'shop', 'mutations')
    codec(folder)
    check(seed('Other.Domain.Sales') == ('Other.Sales', 'Domain'), 'root scope')
    check(seed('Shop.Domain.Shared')[0] is None, 'shared scope')
    maps = {key: report(*v) for key, v in scans.items()}
    save(folder/'maps.json', maps)
    for key, summary in maps.items():
        (folder/(key+'.mmd')).write_text(diagram(summary))
    pairs = {}
    for key, (trial, _, _) in scans.items():
        check(set(maps[key]['candidates']) == {'Shop.Sales', 'Shop.Billing', 'Shop.Shipping', 'Another.Sales'}, 'wrong seeds')
        check(not trial.ends(('Another.Sales', 'depends')) and
              not any(d['provider'] == 'Another.Sales' for d in maps[key]['dependencies']), 'name collision')
        check(diagram(maps[key]).count('.->') == len(maps[key]['dependencies']), 'diagram drift')
        check(all(m['review'] for paths in trial.answers.values() for m in paths), 'automatic approval')
        check(all(d['pattern'] == 'unknown' for d in maps[key]['dependencies']), 'organizational inference')
        pairs[key] = {(ctx, dst) for ctx in maps[key]['candidates'] for dst in trial.ends((ctx, 'upstream'))}
    a, b, c = 'Shop.Sales', 'Shop.Billing', 'Shop.Shipping'
    check(pairs == {'base': {(a, b)}, 'producer': {(c, b)}, 'consumer': {(a, c)}, 'removed': set()},
          'contract edge drift')
    def hit(condition):
        return 'flag' if condition else 'clear'
    return stats, {'contract': hit((a, b) in pairs['base']), 'reverse': hit((b, a) in pairs['base']),
                   'producer-moved': hit((c, b) in pairs['producer']),
                   'consumer-moved': hit((a, c) in pairs['consumer']),
                   'without-contract': hit(bool(pairs['removed'])),
                   'single-layer': 'unknown' if 'Shop.Analytics' in maps['base']['unresolved'] else 'clear'}


def experiment(poc, folder):
    if poc == 'DDD03':
        return mapping(folder)
    if poc == 'DDD04':
        t, glossary = language.prepare()
        return execute([t], folder, 'language', 'fixture'), language.evaluate(t, glossary)
    if poc == 'DDD05':
        t = acl.prepare(source(folder))
        return execute([t], folder, 'translation', 'fixture'), acl.evaluate(t)
    cases = ownership.CASES if poc == 'DB05' else ['write', 'shared']
    db = {case: ownership.run(folder, case) for case in cases}
    trials = [row[0] for row in db.values()]
    if poc == 'DDD02':
        t, owners = boundaries.prepare(source(folder))
        trials.append(t)
    stats = execute(trials, folder, 'boundaries', 'fixture')
    states = {case: ownership.evaluate(*row) for case, row in db.items()}
    return stats, states if poc == 'DB05' else boundaries.evaluate(t, owners, states)


def score(poc, actual):
    expected = LABELS[poc]
    check(expected.keys() == actual.keys(), 'missing or extra cases')
    result = {'cases': len(expected), 'unknown': 0, 'TP': 0, 'FP': 0, 'TN': 0, 'FN': 0}
    for case, truth in expected.items():
        if actual[case] == 'unknown':
            result['unknown'] += 1
        if truth == 'unknown':
            continue
        positive = actual[case] == 'flag'
        result[('T' if positive == (truth == 'flag') else 'F') + ('P' if positive else 'N')] += 1
    result['coverage'] = (len(expected)-result['unknown']) / len(expected)
    check(expected == actual, f'{poc} {result} {actual}')
    return result


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--only', choices=LABELS)
    parser.add_argument('--export', type=Path)
    parser.add_argument('--write', action='store_true')
    args = parser.parse_args()
    if args.only:
        start = time.monotonic()
        with TemporaryDirectory() as directory:
            stats, actual = experiment(args.only, Path(directory))
            if args.export:
                shutil.copytree(directory, args.export/args.only)
            print(json.dumps(dict(metrics=score(args.only, actual), graph=stats, outcomes=actual,
                                  elapsed=round(time.monotonic()-start, 3),
                                  maxRSS=max(resource.getrusage(k).ru_maxrss for k in
                                             (resource.RUSAGE_SELF, resource.RUSAGE_CHILDREN)))))
    else:
        evidence = {}
        opts = []
        if args.export:
            args.export.mkdir(parents=True, exist_ok=False)
            opts = ['--export', str(args.export)]
        for key in LABELS:
            row = json.loads(subprocess.check_output([sys.executable, '-B', __file__, '--only', key, *opts]))
            print(key, row.pop('elapsed'), 'seconds', row.pop('maxRSS'), 'peak RSS', row['metrics'], flush=True)
            evidence[key] = row
        subprocess.run([sys.executable, '-B', ROOT/'test_regressions.py', '-v'], check=True)
        path = ROOT/'results/evidence.json'
        if args.write:
            save(path, evidence)
        check(evidence == json.loads(path.read_text()), 'fixture drift')
