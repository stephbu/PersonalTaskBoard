"""Run the Linux SDK once per build, then assemble only its outputs with BuildKit."""
import fcntl
import json
import os
from pathlib import Path
import subprocess
import tempfile
import uuid

from container_context import copy_input, prepare_context
from build_cache import private_dir

ROOT = Path(__file__).resolve().parents[2]
STACK = json.loads((ROOT / 'src/Build/stack.json').read_text())


def run(*args):
    subprocess.run(['container', *args], cwd=ROOT, check=True)


def compile_linux(source, output, packages, proof):
    name = 'ptb-sdk-' + uuid.uuid4().hex[:12]
    print('Starting disposable SDK', name, STACK['sdkImage'], flush=True)
    run('run', '--rm', '--name', name, '--read-only', '--cap-drop', 'ALL',
        '--uid', str(os.getuid()), '--gid', str(os.getgid()),
        '--cpus', '2', '--memory', '2G',
        '--ulimit', 'nofile=4096:4096', '--ulimit', 'nproc=512:512',
        '--mount', 'type=tmpfs,target=/tmp,size=768M,mode=1777',
        '--mount', f'type=bind,source={source},target=/input,readonly',
        '--mount', f'type=bind,source={packages},target=/packages',
        '--mount', f'type=bind,source={output},target=/output',
        '--entrypoint', '/bin/sh', STACK['sdkImage'], '/input/linux-sdk.sh',
        'proof' if proof else 'runtime')


def build_images(image, proof_image=None):
    if os.getuid() == 0 or ',' in str(ROOT):
        raise ValueError('Run as a non-root user from a path without commas')
    work = private_dir(ROOT, 'work')
    cache = private_dir(work, 'cache')
    packages = private_dir(cache, 'nuget-linux-arm64')
    revision = subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=ROOT, text=True).strip()
    dirty = bool(subprocess.check_output(['git', 'status', '--porcelain'], cwd=ROOT))
    with tempfile.TemporaryDirectory(prefix='sdk-', dir=work) as directory:
        source = Path(directory) / 'input'
        output = Path(directory) / 'output'
        output.mkdir()
        prepare_context(ROOT, source, sdk_runner=True)
        # Separate VMs cannot coordinate via NuGet's guest-local scratch locks.
        with open(cache / 'sdk.lock', 'a', opener=lambda path, flags: os.open(
                path, flags | os.O_NOFOLLOW, 0o600)) as lock:
            fcntl.flock(lock, fcntl.LOCK_EX)
            compile_linux(source, output, packages, proof_image is not None)
        expected = {'app', 'tests'} if proof_image else {'app'}
        if {path.name for path in output.iterdir()} != expected:
            raise ValueError('Unexpected SDK output directories')
        for path in output.rglob('*'):
            if path.is_symlink() or not (path.is_file() or path.is_dir()):
                raise ValueError('Invalid SDK output')
        for path in ['app/Kanban.Server.dll','app/wwwroot/index.html'] + (
                [f"tests/{STACK['targetFramework']}/Kanban.Tests.dll"] if proof_image else []):
            if not (output / path).is_file():
                raise ValueError('Missing SDK output: ' + path)
        copy_input(ROOT, output, ROOT / 'src/Deploy/Dockerfile.apple', 'Dockerfile')
        copy_input(ROOT, output, ROOT / '.dockerignore', '.dockerignore')
        common = ['--progress', 'plain', '--platform', 'linux/arm64', '--cpus', '2', '--memory', '2G',
                  '-f', str(output / 'Dockerfile'), '--build-arg', 'RUNTIME_IMAGE=' + STACK['runtimeImage'],
                  '--label', 'org.opencontainers.image.revision=' + revision,
                  '--label', 'io.personaltaskboard.source-dirty=' + str(dirty).lower()]
        if proof_image:
            run('build', *common, '--target', 'volume-proof', '-t', proof_image, str(output))
        run('build', *common, '-t', image, str(output))
