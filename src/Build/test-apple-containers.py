#!/usr/bin/env python3
"""Verify the filtered build context and hardened Linux ARM64 app on Apple Containers."""
import json
import pathlib
import subprocess
import tempfile
import tarfile
import time
import urllib.error
import urllib.request
import uuid
from container_context import prepare_context

root = pathlib.Path(__file__).resolve().parents[2]
stack = json.loads((root / 'src/Build/stack.json').read_text())
name = 'ptb-phase0-' + uuid.uuid4().hex[:8]
image = 'personaltaskboard:phase0'
port = 5189
# Bypass ambient HTTP proxies for local probes and refuse redirects to other origins.
class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, request, response, code, message, headers, url):
        return None
http = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())

def run(*args, **kwargs):
    return subprocess.run(['container', *args], cwd=root, check=True, **kwargs)

def capture(*args):
    return run(*args, capture_output=True, text=True).stdout

def build(*args):
    revision = subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=root, text=True).strip()
    (root / 'work').mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='container-input-', dir=root / 'work') as directory:
        directory = str(pathlib.Path(directory).resolve())
        prepare_context(root, directory)
        # Only source-derived allowlisted inputs reach the engine, before .dockerignore.
        run('build', '--progress', 'plain', '--platform', 'linux/arm64',
            '--cpus', '2', '--memory', '2G', '-f', str(pathlib.Path(directory) / 'Dockerfile'),
            '--build-arg', 'SDK_IMAGE=' + stack['sdkImage'],
            '--build-arg', 'RUNTIME_IMAGE=' + stack['runtimeImage'],
            '--label', 'org.opencontainers.image.revision=' + revision,
            '--label', 'io.personaltaskboard.source-dirty=' + str(bool(subprocess.check_output(
                ['git', 'status', '--porcelain'], cwd=root, text=True))).lower(), *args, directory)


subprocess.run(['python3', str(root / 'src/Build/test_container_context.py')], check=True)

# Exercise the engine's actual .dockerignore handling with harmless, uniquely owned
# canaries. No real credentials are needed or mounted. Always remove only our files.
canary_root = root / 'src/Kanban.Server' / ('.security-canaries-' + uuid.uuid4().hex)
canary_root.mkdir()
try:
    for filename in ('local.env', '.env', 'identity.p12', 'state.sqlite', 'state.db-wal', 'notes.txt'):
        (canary_root / filename).write_text('NONSECRET BUILD-CONTEXT CANARY\n')
    with tempfile.TemporaryDirectory(prefix='ptb-context-') as directory:
        build('--target', 'context-audit', '--output', 'type=local,dest=' + directory)
        exported = pathlib.Path(directory)
        # Apple 1.2.0 names the local-export directory out.tar. Some engine
        # versions may produce a regular tar; inspect either without unsafe extraction.
        exports = list(exported.glob('out.tar'))
        assert len(exports) == 1, 'expected one exported context'
        payload = exports[0]
        if payload.is_dir():
            members = list(payload.rglob('*'))
            names = {str(member.relative_to(payload)) for member in members if member.is_file()}
            assert not any(member.is_symlink() for member in members), 'link in exported context'
        else:
            with tarfile.open(payload) as archive:
                members = archive.getmembers()
                names = {member.name.removeprefix('./').lstrip('/') for member in members if member.isfile()}
                assert not any(member.issym() or member.islnk() for member in members), 'link in exported context'
        names = {item.removeprefix('linux_arm64/') for item in names}
        assert not any('security-canaries-' in item for item in names), 'build-context canary leaked'
        for required in ('global.json', 'src/Kanban.Server/Program.cs',
                         'src/Kanban.Server/wwwroot/index.html'):
            assert required in names, 'required context file missing: ' + required + '; entries: ' + str(sorted(names)[:15])
    print('PASS allowlisted and engine-filtered context excludes secret/data/unneeded-file canaries', flush=True)
finally:
    for item in canary_root.iterdir():
        item.unlink()
    canary_root.rmdir()

build('-t', image)
image_metadata = json.loads(capture('image', 'inspect', image))[0]
print('Image digest: ' + image_metadata['configuration']['descriptor']['digest'], flush=True)
created = False

def probe():
    for attempt in range(150):
        try:
            with http.open(f'http://127.0.0.1:{port}/health/live', timeout=1) as response:
                assert response.status == 200 and response.read() == b'live'
            break
        except (urllib.error.URLError, ConnectionError, TimeoutError):
            time.sleep(.2)
    else:
        raise RuntimeError('container liveness timeout')
    for path, status in [('/health/ready', 503), ('/api/v1/cards', 400), ('/mcp', 404),
                         ('/boards/invalid', 404), ('/boards/' + 'a' * 32 + '/extra', 404)]:
        try:
            http.open(f'http://127.0.0.1:{port}' + path, timeout=3)
        except urllib.error.HTTPError as error:
            assert error.code == status, (path, error.code)
        else:
            raise AssertionError(path)
    with http.open(f'http://127.0.0.1:{port}/', timeout=3) as response:
        shell = response.read()
        assert b'PersonalTaskBoard' in shell
    with http.open(f'http://127.0.0.1:{port}/boards/' + 'a' * 32, timeout=3) as response:
        assert response.read() == shell
        assert response.headers['Cache-Control'] == 'no-store'
        assert response.headers['Referrer-Policy'] == 'no-referrer'
    print('PASS board links serve only the public shell and reject malformed paths', flush=True)

def security_checks():
    metadata = json.loads(capture('inspect', name))[0]['configuration']
    assert metadata['readOnly'] and metadata['capDrop'] == ['ALL']
    assert not metadata.get('capAdd') and not metadata.get('ssh') and not metadata.get('virtualization')
    assert not metadata.get('publishedSockets')
    assert metadata['resources']['cpus'] == 2
    assert metadata['resources']['memoryInBytes'] == 512 * 1024 * 1024
    ports = metadata['publishedPorts']
    assert len(ports) == 1 and ports[0]['hostAddress'] == '127.0.0.1'
    mounts = metadata['mounts']
    assert len(mounts) == 1 and mounts[0]['destination'] == '/tmp' and 'tmpfs' in mounts[0]['type']
    uid = capture('exec', name, 'id', '-u').strip()
    assert uid.isdigit() and uid != '0', uid
    # Inspect PID 1, rather than assuming the exec process inherited all restrictions.
    status = capture('exec', name, 'cat', '/proc/1/status')
    fields = dict(line.split(':', 1) for line in status.splitlines() if ':' in line)
    for field in ('CapInh', 'CapPrm', 'CapEff', 'CapBnd', 'CapAmb'):
        assert int(fields[field].strip(), 16) == 0, field
    limits = capture('exec', name, 'cat', '/proc/1/limits')
    for line in limits.splitlines():
        if line.startswith('Max open files'):
            assert line.split()[3:5] == ['1024', '1024'], line
        if line.startswith('Max processes'):
            assert line.split()[2:4] == ['128', '128'], line
    # Negative checks fail the test if the forbidden write unexpectedly succeeds.
    run('exec', name, 'sh', '-ec',
        'if touch /app/.security-write-probe 2>/dev/null; then exit 1; fi; '
        'if touch /etc/.security-write-probe 2>/dev/null; then exit 1; fi; '
        'touch /tmp/.security-write-probe; rm /tmp/.security-write-probe; '
        'test ! -e /run/secrets; test ! -d /usr/share/dotnet/sdk; '
        'test ! -e /app/Program.cs; test ! -e /app/.git')
    assert capture('exec', name, 'stat', '-f', '-c', '%T', '/tmp').strip() == 'tmpfs'
    # The generic tmpfs mount has an empty source name in /proc/mounts and df;
    # parse df's fixed trailing columns rather than assuming a source column.
    scratch_kib = int(capture('exec', name, 'df', '-kP', '/tmp').splitlines()[-1].split()[-5])
    assert scratch_kib == 64 * 1024, scratch_kib
    # Exceed the observed mount capacity, without exceeding the 512 MiB VM budget.
    run('exec', name, 'sh', '-ec',
        'if dd if=/dev/zero of=/tmp/.size-probe bs=1M count=65 2>/dev/null; '
        'then rm -f /tmp/.size-probe; exit 1; fi; rm -f /tmp/.size-probe')
    print('PASS effective security: UID ' + uid + ', zero capabilities, read-only writes denied, '
          '2 CPUs/512 MiB, nofile 1024/nproc 128, scratch capacity ' + str(scratch_kib) + ' KiB enforced', flush=True)
    print('Runtime observations: NoNewPrivs=' + fields.get('NoNewPrivs', '').strip()
          + ', Seccomp=' + fields.get('Seccomp', '').strip(), flush=True)

try:
    # Mark ownership before invoking run: a partially failed start can leave a created resource.
    created = True
    run('run', '--name', name, '--detach', '--read-only', '--cap-drop', 'ALL',
        '--cpus', '2', '--memory', '512M',
        '--ulimit', 'nofile=1024:1024', '--ulimit', 'nproc=128:128',
        '--mount', 'type=tmpfs,target=/tmp,size=64M,mode=1777',
        '--env', 'ASPNETCORE_URLS=http://0.0.0.0:8080',
        '--publish', f'127.0.0.1:{port}:8080', image)
    probe()
    security_checks()
    print('PASS frontend 200, liveness 200, readiness 503, private API rejects HTTP, MCP absent', flush=True)
    run('stop', name)
    run('start', name)
    probe()
    security_checks()
    print('PASS stopped/restarted image preserves HTTP and security checks', flush=True)
except BaseException:
    if created:
        subprocess.run(['container', 'logs', name], cwd=root, check=False)
    raise
finally:
    if created:
        subprocess.run(['container', 'stop', name], cwd=root, check=False)
        subprocess.run(['container', 'delete', name], cwd=root, check=False)
