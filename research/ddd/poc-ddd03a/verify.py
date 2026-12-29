"""Controls for grouping, DDD16 evidence, holdout scoring and conservative policy replay."""
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest

from contexts import HERE, communities, hybrid, extract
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


if __name__ == '__main__':
    unittest.main()
