#!/usr/bin/env python3
"""Security regressions for source allowlisting before the engine receives files."""
import pathlib
import os
import tempfile
import unittest
from container_context import PROJECTS, prepare_context

class ContextTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='ptb-context-proof-')
        self.addCleanup(self.temp.cleanup)
        self.root = pathlib.Path(self.temp.name) / 'repository'
        self.output = pathlib.Path(self.temp.name) / 'output'
        for name in ('global.json', 'PersonalTaskBoard.sln', 'src/Directory.Build.props',
                     '.dockerignore', 'src/Deploy/Dockerfile',
                     'src/Kanban.Web/dist/index.html'):
            self.write(name, 'fixture')
        for project in PROJECTS:
            self.write('src/' + project + '/Program.cs', 'source')
            self.write('src/' + project + '/project.csproj', 'project')
            self.write('src/' + project + '/packages.lock.json', '{}')
    def write(self, name, content):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content)
        return path
    def test_allowlist_excludes_local_state_and_preserves_required_inputs(self):
        for name in ('src/Kanban.Server/.env', 'src/Kanban.Server/state.db-wal',
                     'src/Kanban.Server/credentials.json', 'src/Kanban.Server/local.p12',
                     'src/Kanban.Server/bin/private.cs', '.aws/credentials',
                     'src/Kanban.Server/wwwroot/assets/obsolete.js',
                     'src/Kanban.Web/dist/local.env',
                     'src/Kanban.Web/dist/local.p12',
                     'src/Kanban.Web/dist/appsettings.json',
                     'src/Kanban.Web/dist/.ssh/config'):
            self.write(name, 'NONSECRET EXCLUSION CANARY')
        self.write('src/Kanban.Web/dist/assets/main.js', 'javascript')
        prepare_context(self.root, self.output)
        names = {str(p.relative_to(self.output)) for p in self.output.rglob('*') if p.is_file()}
        self.assertIn('src/Kanban.Server/Program.cs', names)
        self.assertIn('src/Kanban.Server/wwwroot/assets/main.js', names)
        self.assertFalse(any('NONSECRET EXCLUSION CANARY' in p.read_text() for p in self.output.rglob('*') if p.is_file()))
    def test_missing_build_never_falls_back_to_server_webroot(self):
        self.write('src/Kanban.Server/wwwroot/index.html', 'obsolete')
        (self.root / 'src/Kanban.Web/dist/index.html').unlink()
        with self.assertRaisesRegex(ValueError, 'Missing frontend output'):
            prepare_context(self.root, self.output)
    def test_source_symlink_rejected_without_importing_target(self):
        target = self.write('outside.txt', 'NONSECRET LINK TARGET')
        (self.root / 'src/Kanban.Server/linked.cs').symlink_to(target)
        with self.assertRaisesRegex(ValueError, 'symlink'):
            prepare_context(self.root, self.output)
    def test_private_umask_does_not_make_public_assets_unreadable(self):
        asset = self.root / 'src/Kanban.Web/dist/index.html'
        asset.chmod(0o600)
        previous = os.umask(0o077)
        try:
            prepare_context(self.root, self.output)
        finally:
            os.umask(previous)
        self.assertEqual(asset.stat().st_mode & 0o777, 0o600)
        self.assertEqual((self.output / 'src/Kanban.Server/wwwroot/index.html').stat().st_mode & 0o777, 0o644)
        self.assertEqual((self.output / 'src/Kanban.Server/wwwroot').stat().st_mode & 0o777, 0o755)
    def test_asset_symlink_rejected(self):
        target = self.write('outside.txt', 'NONSECRET LINK TARGET')
        (self.root / 'src/Kanban.Web/dist/link.js').symlink_to(target)
        with self.assertRaisesRegex(ValueError, 'symlink'):
            prepare_context(self.root, self.output)

if __name__ == '__main__':
    unittest.main()
