"""Linux graph baseline. Only timing, dimensions and parity leave the working directory."""
import argparse
import json
import os
from pathlib import Path
import platform
import statistics
import subprocess
from tempfile import TemporaryDirectory
import time

HERE = Path(__file__).resolve().parent
GRAPH = HERE.parent/'poc-graph01/bin/Release/net10.0/Graph.dll'
LIMIT = json.loads((HERE/'budgets.json').read_text())


def check(condition, message):
    if not condition:
        raise AssertionError(message)


def write(path, data):
    path.write_text(json.dumps(data, sort_keys=True, separators=(',', ':')))
    return path


def run(*args, output):
    with output.open('wb') as f:
        start = time.perf_counter()
        with subprocess.Popen(['dotnet', GRAPH, *args], stdout=f, cwd=HERE) as proc:
            _, status, usage = os.wait4(proc.pid, 0)
            proc.returncode = os.waitstatus_to_exitcode(status)
            check(proc.returncode == 0, 'graph command failed')
        return (time.perf_counter()-start)*1000, usage.ru_maxrss/1024


def dense(n):
    nodes = [dict(kind='BoundedContext', scope='dense', name=str(i)) for i in range(n)]
    edges = [{'from': a, 'relation': 'DependsOn', 'to': b,
              'origin': dict(source='dense', file='generated.json', locator=f'/{i}/{j}',
                             status='Observed', detail='cyclic')}
             for i, a in enumerate(nodes) for j, b in enumerate(nodes) if i != j]
    return dict(dataset='dense', revision=str(n), nodes=nodes, edges=edges, complete=True)


def measure(folder, size=None, report=None):
    snapshot = folder/'graph.json'
    command = (['import', '14o', report.resolve(), 'benchmark', 'fixed'] if report else
               ['pack', write(folder/'input.json', dense(size))])
    elapsed, peaks = [], []
    digest = None
    for _ in range(LIMIT['coldProcesses']):
        ms, peak = run(*command, output=snapshot)
        elapsed.append(ms)
        peaks.append(peak)
        saved = json.loads(snapshot.read_bytes())
        check(digest is None or saved['sha256'] == digest, 'cold result drift')
        digest = saved['sha256']
    graph = saved['graph']
    if report:
        # Fixed observed witness rather than a possibly isolated node.
        witness = json.loads(report.read_bytes())['paths'][0]
        project, name = witness['source'].split('/', 1)
        start = dict(kind='Method', scope=project, name=name)
        pattern = ['Calls+', 'HasEffect']
    else:
        start, pattern = graph['nodes'][0], ['DependsOn+']
    queries = write(folder/'query.json', [dict(start=start, pattern=pattern, maxDepth=64)])
    result = folder/'result.json'
    run('query', snapshot, queries, output=result)
    reference = json.loads(result.read_bytes())['results'][0]
    check(not reference['truncated'], 'query cut')
    if report:
        check(any(m['end']['name'] == witness['target'] and not m['review']
                  for m in reference['matches']), 'missing 14O witness')
    else:
        check(len(reference['matches']) == size, 'missing cycle')
    _, peak = run('profile', snapshot, queries, str(LIMIT['warmSamples']), output=result)
    profile = json.loads(result.read_bytes())
    check(profile['matches'] == len(reference['matches']), 'query drift')
    profile.update(coldMs=statistics.median(elapsed), slowestColdMs=max(elapsed),
                   peakMiB=max(peak, *peaks, profile.pop('peakBytes')/1048576),
                   snapshotBytes=snapshot.stat().st_size)
    profile['withinBudget'] = (max(elapsed) <= LIMIT['maxColdMs'] and
                               profile['reloadMs'] <= LIMIT['maxReloadMs'] and
                               profile['p99Ms'] <= LIMIT['maxWarmP99Ms'] and
                               profile['peakMiB'] <= LIMIT['maxPeakMiB'])
    return {k: round(v, 4) if isinstance(v, float) else v for k, v in profile.items()}


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--report', type=Path)
    parser.add_argument('--smoke', action='store_true')
    args = parser.parse_args()
    sdk = subprocess.check_output(['dotnet', '--version'], cwd=GRAPH.parents[3], text=True).strip()
    check(platform.system() == 'Linux' and platform.machine() == 'x86_64' and sdk.startswith('10.0.1'),
          'unsupported benchmark runner')
    # Other work on the machine changes every timing below. Record it next to the samples.
    load = round(os.getloadavg()[0]/os.cpu_count(), 2)
    with TemporaryDirectory() as temp:
        sizes = [None] if args.report else LIMIT['denseSizes'][:1] if args.smoke else LIMIT['denseSizes']
        for size in sizes:
            print(json.dumps(dict(sdk=sdk, startLoadPerCpu=load, **measure(Path(temp), size, args.report))), flush=True)
