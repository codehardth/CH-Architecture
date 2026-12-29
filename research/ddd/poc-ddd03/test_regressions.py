"""Exercise source and policy mutations separately from the scored controls."""
import json
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

from verify import ROOT, TOOL, acl, boundaries, cli, execute, ownership, project, report


class StrategicRegressions(unittest.TestCase):
    def setUp(self):
        self.folder = Path(self.enterContext(TemporaryDirectory()))
        self.src = self.folder / 'src'
        self.src.mkdir()

    def mutate_shop(self, before, after):
        shop = (ROOT/'fixtures/Shop.cs').read_text()
        self.assertEqual(shop.count(before), 1)
        (self.src/'Shop.cs').write_text(shop.replace(before, after))
        shutil.copy(ROOT.parent/'poc-ddd05/Mapping.cs', self.src)
        data = cli(TOOL, 'scan', self.src)
        self.assertEqual((data['syntaxErrors'], data['unresolved'], data['skipped']), (0, 0, 0))
        return data

    def test_conditional_vendor_property(self):
        data = self.mutate_shop('Accepted(Outcome Status);', '''Accepted(Outcome Status)
        {
            public string RawCode => Shop.Sales.Adapters.Gateway.Fetch()?.Code ?? "";
        }''')
        trial = acl.prepare(data)
        execute([trial], self.folder, 'translation', 'conditional')
        self.assertEqual(acl.evaluate(trial)['Accepted'], 'flag')
        self.assertEqual(trial.answers['Accepted'][0]['path'][0]['origin']['detail'], 'Code')

    def test_direct_import_in_method(self):
        data = self.mutate_shop('Local() => 1;', 'Local() => new Shop.Sales.Domain.Order(1).Id;')
        trial, owners = boundaries.prepare(data)
        execute([trial], self.folder, 'boundaries', 'inline')
        policy = json.loads(boundaries.POLICY.read_text())
        for name in ('Local', 'Run'):
            self.assertEqual(boundaries.decide(trial, owners, policy, 'Shop.Billing', name), 'flag')

    def test_parallel_grants_preserve_table_and_operation(self):
        shares = ownership.SHARES | {('Billing', 'Reports', 'payments', 'Reads')}
        expected = {'shared': 'clear', 'other-table': 'clear', 'shared-write': 'flag', 'read': 'flag'}
        with patch.object(ownership, 'SHARES', shares):
            cases = {key: ownership.run(self.folder, key) for key in expected}
        execute([row[0] for row in cases.values()], self.folder, 'ownership', 'parallel')
        self.assertEqual({key: ownership.evaluate(*row) for key, row in cases.items()}, expected)

    def test_contract_in_enclosing_generic(self):
        data = self.mutate_shop('public record Ship(int Id);', '''
            public class Envelope<T> { public class Result {} }
            public record Ship(Envelope<Shop.Sales.Contracts.Submitted>.Result Value);''')
        trial, seeds, support = project(data, 'nested')
        execute([trial], self.folder, 'survey', 'nested')
        deps = report(trial, seeds, support)['dependencies']
        self.assertEqual([(d['provider'], d['contracts'], d['signature']) for d in deps
                          if d['consumer'] == 'Shop.Shipping'],
                         [('Shop.Sales', ['Shop.Sales.Contracts.Submitted'], 1)])
        self.assertIn('Shop.Shipping', trial.ends(('Shop.Sales', 'upstream')))

    def test_nested_types_in_excluded_containers(self):
        for file in ('A.cs', 'B.cs'):
            suffix = file[0]
            (self.src/file).write_text('''namespace Shop.Billing.Application;
                file class Hidden { public class Nested { public static int Id => 1; } }
                class Conflict { public class NestedSUFFIX {} }
                partial class Visible { public int ReadSUFFIX() => Hidden.Nested.Id; }
            '''.replace('SUFFIX', suffix))
        data = cli(TOOL, 'scan', self.src)
        self.assertEqual(data['syntaxErrors'], 0)
        self.assertEqual([r['name'] for r in data['types']], ['Shop.Billing.Application.Visible'] * 2)
        self.assertEqual(data['links'], [])

    def test_relative_survey_output(self):
        shutil.copy(ROOT/'fixtures/Shop.cs', self.src)
        shutil.copy(ROOT.parent/'poc-ddd05/Mapping.cs', self.src)
        subprocess.run([sys.executable, '-B', ROOT/'survey.py', 'src', 'out/map'],
                       cwd=self.folder, check=True)
        output = self.folder/'out/map'
        summary = json.loads((output/'map.json').read_text())
        self.assertIn('Shop.Sales', summary['candidates'])
        self.assertTrue((output/'snapshot.json').is_file())
        self.assertTrue((output/'witnesses.json').is_file())


if __name__ == '__main__':
    unittest.main()
