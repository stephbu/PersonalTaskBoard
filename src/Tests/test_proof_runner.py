"""Regression checks for executable proof selection."""
import json
import os
from pathlib import Path
import subprocess
import unittest

ROOT = Path(__file__).resolve().parents[2]
FRAMEWORK = json.loads((ROOT / 'src/Build/stack.json').read_text())['targetFramework']
DLL = ROOT / 'src/Tests/Kanban.Tests/bin/Release' / FRAMEWORK / 'Kanban.Tests.dll'
DOTNET = os.environ.get('DOTNET_ROOT', str(ROOT / '.dotnet')) + '/dotnet'


def run(*args):
    return subprocess.run([DOTNET, str(DLL), *args], cwd=ROOT, text=True, capture_output=True)


class ProofRunnerTests(unittest.TestCase):
    def test_list_has_unique_selectable_names(self):
        result = run('--list-suites')
        self.assertEqual(result.returncode, 0, result.stderr)
        names = result.stdout.splitlines()
        self.assertIn('envelopes', names)
        self.assertIn('sqlite-revisions', names)
        self.assertIn('worker-sessions', names)
        self.assertIn('oauth-http-mcp-refresh', names)
        self.assertEqual(len(names), len(set(names)))

    def test_select_only_requested_suites(self):
        result = run('--suite', 'envelopes', 'oauth-rules')
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual([line for line in result.stdout.splitlines() if line.startswith('RUN suite ')],
                         ['RUN suite envelopes', 'RUN suite oauth-rules'])

    def test_invalid_selection_fails_before_running_any_suite(self):
        for args in [('--suite',), ('--suite', 'envelopes', 'missing'),
                     ('--suite', 'envelopes', 'envelopes'), ('--unknown',)]:
            with self.subTest(args=args):
                result = run(*args)
                self.assertNotEqual(result.returncode, 0)
                self.assertNotIn('RUN suite ', result.stdout)


if __name__ == '__main__':
    unittest.main()
