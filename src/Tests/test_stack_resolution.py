"""Regression checks for weekly .NET stack rechecking; no network access."""
import contextlib
import datetime
import io
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Build'))
import resolve


def ago(days):
    return (datetime.datetime.now(datetime.timezone.utc) - datetime.timedelta(days=days)).isoformat()


def stack(sdk='10.0.100', days=30, revision='old'):
    return {'resolvedUtc': ago(days), 'targetFramework': 'net10.0', 'sdk': sdk,
            'runtime': '10.0.0', 'sourceRevision': revision}


class StackResolutionTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        (self.root / 'src/Build').mkdir(parents=True)
        self.stack_path = self.root / 'src/Build/stack.json'
        self.stamp = self.root / '.dotnet/stack-checked'
        patch = mock.patch.object(resolve, 'root', self.root)
        patch.start()
        self.addCleanup(patch.stop)

    def write(self, value, stamp=None):
        self.stack_path.write_text(json.dumps(value, indent=2) + '\n')
        if stamp:
            self.stamp.parent.mkdir(exist_ok=True)
            self.stamp.write_text(stamp)

    def run_resolve(self, *args, **discover):
        with mock.patch.object(resolve, 'discover', **discover) as upstream, \
                contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
            resolve.main(list(args))
        return upstream.call_count

    def test_recent_stamp_or_resolution_skips_upstream(self):
        for value, stamp in [(stack(), ago(6)), (stack(days=6), None), (stack(days=6), 'corrupt')]:
            with self.subTest(stamp=stamp):
                self.write(value, stamp)
                self.assertEqual(self.run_resolve(), 0)

    def test_expired_corrupt_or_future_times_check_upstream(self):
        for stamp in [ago(8), 'corrupt', ago(-1), '2026-01-01T00:00:00']:
            with self.subTest(stamp=stamp):
                self.write(stack(), stamp)
                self.assertEqual(self.run_resolve(return_value=stack(days=0)), 1)

    def test_changed_stack_updates_all_files_and_stamp(self):
        self.write(stack())
        self.run_resolve(return_value=stack('10.0.200', days=0))
        self.assertEqual(json.loads(self.stack_path.read_text())['sdk'], '10.0.200')
        self.assertEqual(json.loads((self.root / 'global.json').read_text())['sdk']['version'], '10.0.200')
        self.assertIn('net10.0', (self.root / 'src/Directory.Build.props').read_text())
        self.assertTrue(self.stamp.exists())

    def test_refresh_of_unchanged_stack_preserves_record(self):
        self.write(stack(), ago(1))
        before, stamp = self.stack_path.read_text(), self.stamp.read_text()
        self.assertEqual(self.run_resolve('--refresh', return_value=stack(days=0, revision='new')), 1)
        self.assertEqual(self.stack_path.read_text(), before)
        self.assertNotEqual(self.stamp.read_text(), stamp)

    def test_unavailable_upstream_falls_back_only_without_refresh(self):
        self.write(stack(), ago(8))
        before, stamp = self.stack_path.read_text(), self.stamp.read_text()
        failure = resolve.Unavailable('offline')
        self.run_resolve(side_effect=failure)
        with self.assertRaises(SystemExit):
            self.run_resolve('--refresh', side_effect=failure)
        self.assertEqual((self.stack_path.read_text(), self.stamp.read_text()), (before, stamp))
        self.stack_path.unlink()
        with self.assertRaises(SystemExit):
            self.run_resolve(side_effect=failure)

    def test_integrity_failure_is_not_treated_as_offline(self):
        self.write(stack())
        with self.assertRaises(SystemExit):
            self.run_resolve(side_effect=SystemExit('digest mismatch'))
        self.assertFalse(self.stamp.exists())


if __name__ == '__main__':
    unittest.main()
