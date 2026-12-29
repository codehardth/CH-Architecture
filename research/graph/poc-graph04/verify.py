"""For each revision compare canonical snapshots, including all witness sites."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import time
import resource

from incremental import update, HERE
from evolution import compare, graph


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
    try:
        update(root, inventory, folder/'bad', previous)
    except ValueError:
        return times
    raise AssertionError('corrupt cache accepted')


if __name__ == '__main__':
    with TemporaryDirectory() as temp:
        budgets = json.loads((HERE.parent/'poc-graph06/budgets.json').read_bytes())
        samples = run(Path(temp))
        peak = max(resource.getrusage(k).ru_maxrss for k in (resource.RUSAGE_SELF, resource.RUSAGE_CHILDREN))/1024
        print(json.dumps(dict(samples=samples, peakMiB=peak,
                              withinBudget=max(s['ms'] for s in samples) <= budgets['maxUpdateMs']
                              and peak <= budgets['maxPeakMiB'])))
