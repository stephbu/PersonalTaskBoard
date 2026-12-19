"""Provide only a local check assembly to an Apple test or demo container."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[2]
STACK = json.loads((ROOT / 'src/Build/stack.json').read_text())


def probe_mount():
    project = ROOT / 'src/Tests/RuntimeProbe'
    env = dict(os.environ, DOTNET_CLI_HOME=str(Path(tempfile.gettempdir()) / 'ptb-dotnet-home'),
               DOTNET_CLI_TELEMETRY_OPTOUT='1', EnableSourceControlManagerQueries='false')
    subprocess.run([ROOT / '.dotnet/dotnet', 'build', project, '-c', 'Release',
                    '-p:RestoreLockedMode=true', '--disable-build-servers'], cwd=ROOT, env=env, check=True)
    dll = 'RuntimeProbe.dll'
    contents = (project / 'bin/Release' / STACK['targetFramework'] / dll).read_bytes()
    # A stable, narrow directory survives a demo stop/start without sharing source or SDK caches.
    parent = ROOT / 'work' / 'runtime-probes'
    directory = parent / hashlib.sha256(contents).hexdigest()
    if directory.resolve() != directory or ',' in str(directory):
        raise ValueError('Unsafe probe directory')
    directory.mkdir(parents=True, exist_ok=True)
    path = directory / dll
    if not path.exists():
        with path.open('xb') as out:
            out.write(contents)
    if path.is_symlink() or list(directory.iterdir()) != [path] or path.read_bytes() != contents:
        raise ValueError('Unexpected runtime probe contents')
    path.chmod(0o444)
    directory.chmod(0o755)
    return f'type=bind,source={directory},target=/probe,readonly'


def check_runtime(name, mode):
    subprocess.run(['container', 'exec', name, 'dotnet', 'exec', '--runtimeconfig',
                    '/app/Kanban.Server.runtimeconfig.json', '/probe/RuntimeProbe.dll', mode], check=True)
