"""For each revision compare canonical snapshots, including all witness sites."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import time
import resource

from incremental import update, digest, HERE
from evolution import broken, compare, graph


def check(value, why):
    if not value:
        raise AssertionError(why)


def run(folder):
    root = folder/'src'
    root.mkdir()
    projects = {}
    inventory = dict(dataset='store', projects=projects)
    def put(name, files, deps):
        projects[name] = dict(files=list(files), depends=deps)
        for path, body in files.items():
            (root/path).write_text(body)
    def contract(name='Order'):
        return f'namespace Store.Domain; public record {name}(int Id);'
    def use(name='Order'):
        return f'namespace Store.Application; public record Submit(Store.Domain.{name} Item);'
    put('domain', {'Order.cs': contract()}, [])
    put('app', {'Use.cs': use()}, ['domain'])
    put('other', {'Other.cs': 'namespace Other.Domain; public record Order;'}, [])
    previous = None
    times = []
    def step(name, expected, *, imports=True, fallback=False):
        nonlocal previous
        folder1, folder2 = folder/name, folder/(name+'-clean')
        start = time.perf_counter()
        result = update(root, inventory, folder1, previous)
        elapsed = time.perf_counter()-start
        start = time.perf_counter()
        clean = update(root, inventory, folder2)
        clean_time = time.perf_counter()-start
        check(result['sha256'] == clean['sha256'] and
              (folder1/'snapshot.json').read_bytes() == (folder2/'snapshot.json').read_bytes(), name)
        check(set(result['rebuilt']) == set(expected) and result['fallback'] == fallback, name)
        doc = graph('unpack', folder1/'snapshot.json')
        refs = [e for e in doc['edges'] if e['relation'] == 'Imports']
        check(bool(refs) == imports, name+' stale link')
        if refs:
            check(refs[0]['to']['scope'] == 'domain', 'other project collision')
        if name == 'rename':
            diff = compare(graph('unpack', previous/'snapshot.json'), doc)
            check({r['change'] for r in diff['changes']} == {'location-only'}, 'rename changed intent')
            check('Use.cs' not in json.dumps(doc), 'obsolete site')
        if name != 'initial':
            times.append(dict(name=name, ms=round(elapsed*1000, 2), cleanMs=round(clean_time*1000, 2),
                              rebuilt=len(expected)))
        previous = folder1
    step('initial', projects)
    step('noop', [])
    put('app', {'Renamed.cs': use()}, ['domain'])
    (root/'Use.cs').unlink()
    step('rename', ['app'])
    put('domain', {'Order.cs': contract('Purchase')}, [])
    step('type-rename', ['domain', 'app'], imports=False)
    put('app', {'Renamed.cs': use('Purchase')}, ['domain'])
    step('signature', ['app'])
    projects['app']['depends'] = []
    step('lost-ref', ['app'], imports=False)
    put('domain', {'Generated.g.cs': contract('Purchase')}, [])
    projects['app']['depends'] = ['domain']
    step('generated', ['domain', 'app'])
    put('domain', {'Generated.g.cs': contract('Changed')}, [])
    step('generator-change', ['domain', 'app'], imports=False)
    projects.pop('domain')
    projects['app']['depends'] = []
    step('deleted', ['app'], imports=False)
    projects['app']['depends'] = None
    step('unknown', projects, imports=False, fallback=True)
    path = previous/'state.json'
    state = json.loads(path.read_bytes())
    state['stamps'] = {}
    path.write_text(json.dumps(state))
    rejects(lambda: update(root, inventory, folder/'bad', previous), 'corrupt cache')
    return times


def controls(folder):
    """A chain in namespaces without a layer name, unreadable source and inputs that must be refused."""
    root = folder/'src'
    root.mkdir()
    body = {'Core.cs': 'namespace Shop.Core; public record Money(int Value);',
            'Data.cs': 'namespace Shop.Infrastructure; public record Row(Shop.Core.Money Total);',
            'Api.cs': 'namespace Shop.Api; public record Reply(Shop.Core.Money Total, Shop.Infrastructure.Row Row);'}
    projects = {'core': dict(files=['Core.cs'], depends=[]), 'data': dict(files=['Data.cs'], depends=['core']),
                'api': dict(files=['Api.cs'], depends=['data'])}
    inventory = dict(dataset='chain', projects=projects)
    def write(**changed):
        for name, text in (body | {k+'.cs': v for k, v in changed.items()}).items():
            (root/name).write_text(text)
    def step(name, previous=None, **expected):
        result = update(root, inventory, folder/name, previous and folder/previous)
        for k, v in expected.items():
            check(result[k] == v, f'{name} {k}')
        if previous:
            check(result['sha256'] == update(root, inventory, folder/(name+'-clean'))['sha256'], name)
        doc = graph('unpack', folder/name/'snapshot.json')
        return doc, {(e['from']['name'], e['to']['name']) for e in doc['edges'] if e['relation'] == 'Imports'}
    write()
    base, links = step('base', syntaxErrors={})
    money = {('Shop.Infrastructure.Row', 'Shop.Core.Money'), ('Shop.Api.Reply', 'Shop.Core.Money')}
    check(links == money | {('Shop.Api.Reply', 'Shop.Infrastructure.Row')}, 'transitive references')

    # The far end of the chain changes. Both dependents lose their reference.
    write(Core='namespace Shop.Core; public record Cash(int Value);')
    head, links = step('chain', 'base', rebuilt=['api', 'core', 'data'])
    check(not links & money, 'stale transitive reference')

    def statuses(before, after):
        rows = compare(*(graph('unpack', folder/n/'snapshot.json') for n in (before, after)),
                       broken(folder/before/'snapshot.json') | broken(folder/after/'snapshot.json'))['changes']
        return {r['status'] for r in rows if r['key'][1] == 'Imports'}
    write(Data='namespace Shop.Infrastructure; public record Row;')
    step('removed', 'base', syntaxErrors={})
    write(Data='namespace Shop.Infrastructure; public record Row(Shop.Core. Total;')
    step('unreadable', 'base', rebuilt=['api', 'data'])
    check(broken(folder/'unreadable/snapshot.json') == {'api', 'data'}, 'dependents of unreadable source')
    check(statuses('base', 'removed') == {'coverage-gap'}, 'removed reference')
    check(statuses('base', 'unreadable') == {'syntax-error'}, 'unreadable source reported as a removal')
    check(statuses('unreadable', 'base') == {'syntax-error'}, 'repaired source reported as an addition')

    # A pass with full visibility must not leave references that no project declares.
    write()
    projects['data']['depends'] = []
    projects['core']['depends'] = ['later']
    _, links = step('blind', fallback=True)
    check(money <= links, 'full visibility')
    (root/'Later.cs').write_text('namespace Shop.Later; public class Added;')
    projects['later'] = dict(files=['Later.cs'], depends=[])
    _, links = step('known', 'blind', rebuilt=['api', 'core', 'data', 'later'], fallback=False)
    check(not links & money, 'undeclared reference survived')
    projects.pop('later')
    projects['core']['depends'] = []

    # A new scanner cannot reuse the fragments of an older one.
    projects['data']['depends'] = ['core']
    state = json.loads((folder/'base/state.json').read_bytes())
    state.pop('checksum')
    state['engine'] = 'older'
    (folder/'base/state.json').write_text(json.dumps(state | {'checksum': digest(state)}))
    step('engine', 'base', rebuilt=['api', 'core', 'data'])

    (folder/'Outside.cs').write_text('class Outside;')
    core = projects['core']
    refused = {'shared source': projects | {'copy': core}, 'escape': dict(core=dict(files=['../Outside.cs'], depends=[])),
               'empty': {}}
    for name, bad in refused.items():
        rejects(lambda: update(root, inventory | {'projects': bad}, folder/'bad'), name)
    rejects(lambda: update(root, inventory | {'dataset': 'other'}, folder/'bad', folder/'chain'), 'dataset')


def rejects(action, why):
    try:
        action()
    except ValueError:
        return
    raise AssertionError(why+' accepted')


if __name__ == '__main__':
    with TemporaryDirectory() as temp:
        controls(Path(temp))
    with TemporaryDirectory() as temp:
        budgets = json.loads((HERE.parent/'poc-graph06/budgets.json').read_bytes())
        samples = run(Path(temp))
        peak = max(resource.getrusage(k).ru_maxrss for k in (resource.RUSAGE_SELF, resource.RUSAGE_CHILDREN))/1024
        print(json.dumps(dict(samples=samples, peakMiB=peak,
                              withinBudget=max(s['ms'] for s in samples) <= budgets['maxUpdateMs']
                              and peak <= budgets['maxPeakMiB'])))
