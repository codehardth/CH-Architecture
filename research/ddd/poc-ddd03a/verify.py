"""Controls for grouping, DDD16 evidence, holdout scoring and conservative policy replay."""
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest import mock

from contexts import HERE, communities, hybrid, extract, layer, read_ddd
sys.path.insert(0, str(HERE.parent/'poc-ddd16a'))
from evaluate import modules, partitions, predict, evaluate, revision

FIXTURE = """
namespace Clinic.Domain.Care
{
    public abstract class AggregateRoot {}
    public class Visit : AggregateRoot
    {
        public int Id { get; init; }
        private readonly List<Note> notes = new();
        public void Add() => notes.Add(new Note());
    }
    public class Note { public int Id { get; init; } }
}
namespace Clinic.Application.Abstractions
{
    public interface IVisitRepository { void AddAsync(Clinic.Domain.Care.Visit visit); }
}
namespace Clinic.Domain.Billing { public record Invoice(int Id); }
namespace Clinic.Application.Billing
{
    public record Issue(Clinic.Application.Abstractions.IVisitRepository Repository);
}
"""


class SurveyTests(unittest.TestCase):
    def test_end_to_end(self):
        with TemporaryDirectory() as folder:
            work = Path(folder)
            root = work/'src'
            root.mkdir()
            (root/'Clinic.cs').write_text(FIXTURE)
            (root/'Clinic.Domain.csproj').write_text(
                '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
                '<ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>')
            subprocess.run(['dotnet', 'new', 'sln', '--format', 'sln', '-n', 'Clinic'], cwd=root, check=True)
            subprocess.run(['dotnet', 'sln', 'Clinic.sln', 'add', 'Clinic.Domain.csproj'], cwd=root, check=True)
            out = work/'out'
            subprocess.run([sys.executable, '-B', HERE/'contexts.py', root, out, '--trusted-solution'], check=True)
            report = json.loads((out/'map.json').read_text())
            self.assertEqual(set(report['candidates']), {'Clinic.Care', 'Clinic.Billing'})
            self.assertEqual(report['partitions']['namespace']['groups'], 1)
            self.assertEqual(report['evidence']['Clinic.Care']['support'], 'inferred-layer')
            self.assertEqual(report['dependencies'][0]['provider'], 'Clinic.Care')
            self.assertFalse(json.loads((out/'snapshot.json').read_text())['graph']['complete'])
            ddd, source = [json.loads((out/f).read_text()) for f in ('ddd.json', 'source.json')]
            roots, signals = extract(source, ddd)
            self.assertIn('Clinic.Domain.Care.Visit', roots)
            self.assertEqual({k[0] for k in signals}, {'child', 'repository'})
            self.assertEqual(evaluate(out)['reviewInventory']['pairs'], 1)
            reviewed = dict(revision=revision(out), reviewedBy='fixture', cases=[
                dict(rule='DDD03', key=['Clinic.Billing', 'Clinic.Care'], label=True)])
            self.assertEqual(evaluate(out, reviewed)['scores']['DDD03']['TP'], 1)
            with self.assertRaises(ValueError):
                evaluate(out, reviewed | {'revision': 'stale'})
            ddd['contexts'].append({'type': 'Other/Clinic.Domain.Care.Visit'})
            self.assertNotIn('Clinic.Domain.Care.Visit', extract(source, ddd)[0])

    def survey(self, types, links=(), child=(), repository=(), role='Child'):
        """DDD16 output reduced to the fields that the projection reads."""
        rows = [dict(name=n, ns=n.rpartition('.')[0], file=f'{i}.cs', line=1) for i, n in enumerate(types)]
        witness = dict(file='0.cs', line=1)
        ddd = dict(contexts=[{'type': 'P/'+n} for n in set(types)],
                   rootReviews=[dict(type='P/'+r, status='Candidate') for r in {o for o, _ in [*child, *repository]}],
                   ownership=[dict(link=dict(owner='P/'+o, child='P/'+c), role=role, evidence=[witness]) for o, c in child],
                   aggregates=[dict(evidence=[dict(witness, kind='repository', type='P/'+n, target='P/'+o)])
                               for o, n in repository])
        data = dict(types=rows, links=[{'from': a, 'to': b, 'kind': 'call', 'file': '0.cs', 'line': 1} for a, b in links])
        return hybrid(data, ddd)

    def test_support_labels(self):
        visit, note = 'S.Domain.Care.Visit', 'S.Domain.Common.Note'
        bill = ['S.Domain.Bill.Invoice', 'S.Application.Bill.Issue']
        store = 'S.Application.Common.IVisits'
        def level(*args, **kwargs):
            row = self.survey(*args, **kwargs)[3]['evidence']['S.Care']
            return row['support'], row['inferredLayers']
        care = [visit, 'S.Application.Care.Admit']
        self.assertEqual(level(care), ('namespace', []))
        # A propagated child does not make a declared application layer inferred.
        self.assertEqual(level([*care, note], child=[(visit, note)]), ('corroborated', []))
        self.assertEqual(level([*care, note], child=[(visit, note)], role='Reference'), ('namespace', []))
        self.assertEqual(level([*care, note], [(visit, note), (visit, care[1])], child=[(visit, note)]),
                         ('graph-and-domain', []))
        # Two partial declarations of one repository are still a single inferred type.
        self.assertEqual(level([visit, store, store], repository=[(visit, store)]), ('inferred-layer', ['Application']))
        # A conflict stays visible when the layer is inferred too.
        other = 'S.Domain.Care.Line'
        _, assigned, _, audit = self.survey([visit, store, other, *bill], child=[(bill[0], other), (visit, other)],
                                            repository=[(visit, store)])
        self.assertEqual(audit['conflicts'], [other])
        self.assertEqual(audit['evidence']['S.Care']['support'], 'conflict')
        self.assertEqual(audit['evidence']['S.Care']['inferredLayers'], ['Application'])
        self.assertTrue(all('child' not in row for row in audit['evidence'].values()))
        self.assertEqual(assigned[other], 'S.Care')

    def test_paired_namespaces(self):
        names = ['Co.Sales.Domain.Orders.Order', 'Co.Sales.Application.Orders.Place', 'Co.Sales.IntegrationEvents.Placed']
        projection, assigned, _, _ = self.survey(names)
        self.assertEqual(assigned, {n: 'Co.Sales' for n in names})
        self.assertIn('Contract:'+names[2], projection[0].nodes)
        self.assertEqual(layer('Co.Sales.Other'), (None, None))
        # One dense cluster across two contexts supports neither.
        a, b = 'S.Domain.A.X', 'S.Domain.B.Y'
        types = [a, 'S.Application.A.P', b, 'S.Application.B.Q']
        audit = self.survey(types, [(x, y) for x in types for y in types if x < y])[3]['evidence']
        self.assertEqual([audit[k].get('mixedClusterTypes') for k in ('S.A', 'S.B')], [2, 2])
        self.assertTrue(all('cohesiveTypes' not in row for row in audit.values()))

    def test_capture_guards(self):
        with TemporaryDirectory() as folder:
            root = Path(folder).resolve()
            (root/'A.cs').touch()
            manifest = root/'manifest.json'
            def attempt(where=root, **change):
                project = dict(name='A.Domain', build=True, files=[str(root/'A.cs')], references=[]) | change
                manifest.write_text(json.dumps(dict(root=str(where), projects=[project])))
                return read_ddd(root, manifest, root)
            for bad in (dict(where=root.parent), dict(build=False), dict(name='A.Web'), dict(files=['/elsewhere.cs'])):
                with self.assertRaisesRegex(ValueError, 'manifest|scope'):
                    attempt(**bad)
            for coverage in ([], [dict(errors=1, scanned=True)], [dict(errors=0, scanned=False)]):
                with (mock.patch('contexts.subprocess.check_output', return_value=json.dumps(dict(coverage=coverage))),
                      self.assertRaisesRegex(ValueError, 'coverage')):
                    attempt()

    def test_partition_and_isolation(self):
        data = {'links': [{'from': a, 'to': b} for a, b in [('a', 'b'), ('c', 'd'), ('z', 'z')]]}
        groups = communities(data)
        self.assertEqual(groups, communities({'links': data['links'][::-1]}))
        self.assertEqual(groups['a'], groups['b'])
        self.assertNotEqual(groups['a'], groups['c'])
        self.assertNotIn('z', groups)
        self.assertEqual(partitions(dict(a=1, b=1, c=2, d=3), dict(a=1, b=2, c=1)),
                         dict(types=4, assigned=3, TP=0, FP=1, FN=1, TN=1, unresolved=3, coverage=.5))

    def test_one_layer_and_holdout(self):
        row = dict(name='A.Domain.X.Y', ns='A.Domain.X', file='Modules/Z/Domain/T.cs', line=1)
        data = dict(types=[row], links=[])
        self.assertEqual(modules(data), {'A.Domain.X.Y': 'Z'})
        self.assertFalse(hybrid(data, {})[1])
        data['types'].append(row | {'file': 'Modules/B/Domain/T.cs'})
        self.assertFalse(modules(data))

    def test_policy(self):
        src = dict(types=[dict(name='A.Order', ns='A.Domain')],
                   links=[{'from': 'A.Order', 'to': 'Vendor.Status'}])
        mapping = dict(dependencies=[dict(consumer='A', provider='B')])
        keys = dict(DDD02=['A', 'B'], DDD03=['A', 'B'], DDD04=['A', 'Order', 'A.Order'],
                    DDD05=['A.Order', 'Vendor.Status'], DB05=['A', 'Writes', 'invoices'])
        cases = [dict(rule=k, key=v, label=True) for k, v in keys.items()]
        policy = dict(allowed=[], glossary={'A': {'Order': 'purchase'}}, senses={'A.Order': {'Order': 'job'}},
                      vendorTypes=['Vendor.Status'], owners={'invoices': 'B'}, executed=[keys['DB05']])
        def score(rules, rows):
            return predict(src, mapping, {'A.Order': 'A'}, rules, rows)
        self.assertTrue(all(s['TP'] == 1 for s in score(policy, cases).values()))
        self.assertEqual(score({}, cases)['DB05']['unresolved'], 1)
        self.assertEqual(score({}, cases)['DDD04']['unresolved'], 1)
        policy.update(shares=[keys['DB05']], translations=[keys['DDD05']], allowed=[keys['DDD02']])
        controls = score(policy, cases)
        self.assertTrue(all(controls[k]['FN'] == 1 for k in ('DB05', 'DDD02', 'DDD05')))
        self.assertEqual(score({}, [cases[1] | {'label': None}])['DDD03']['unlabeled'], 1)
        with self.assertRaises(ValueError):
            score({}, cases*2)

        # A finding that the reader missed counts as FN only once the reviewer closes that inventory.
        absent = [dict(rule='DDD02', key=['A', 'Z'], label=True), dict(rule='DDD03', key=['A', 'Z'], label=True),
                  dict(rule='DDD05', key=['A.Order', 'Vendor.Lost'], label=True)]
        rules = dict(allowed=[], vendorTypes=['Vendor.Lost'])
        self.assertTrue(all(score(rules, absent)[k]['unresolved'] == 1 for k in ('DDD02', 'DDD03', 'DDD05')))
        closed = score(rules | dict(completePairs=True), absent)
        self.assertEqual([closed[k]['FN'] for k in ('DDD02', 'DDD03', 'DDD05')], [1, 1, 0])
        self.assertEqual(score(rules | dict(completeImports=True), absent)['DDD05']['FN'], 1)
        # A complete inventory without a policy still cannot decide a violation.
        silent = score(dict(completePairs=True, completeImports=True), absent)
        self.assertEqual([silent[k]['unresolved'] for k in ('DDD02', 'DDD05')], [1, 1])

    def test_review_guards(self):
        with TemporaryDirectory() as folder:
            out = Path(folder)
            for name, value in dict(source=dict(types=[], links=[]), map=dict(dependencies=[]),
                                    partitions=dict(hybrid={})).items():
                (out/(name+'.json')).write_text(json.dumps(value))
            good = dict(revision=revision(out), reviewedBy='fixture')
            evaluate(out, good)
            for bad, proxy, why in [(good | {'reviewedBy': ' '}, False, 'provenance'), (good, True, 'separate'),
                                    (good | {'types': {'Unknown': 'A'}}, False, 'unknown')]:
                with self.assertRaisesRegex(ValueError, why):
                    evaluate(out, bad, proxy)


if __name__ == '__main__':
    unittest.main()
