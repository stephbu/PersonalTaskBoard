#!/usr/bin/env python3
"""Build/run a private, persistent localhost demo with Apple Containers."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import socket
import ssl
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
from container_context import prepare_context

ROOT = Path(__file__).resolve().parents[2]
OWNER_KEY = 'io.personaltaskboard.demo-owner'
OWNER = hashlib.sha256(str(ROOT).encode()).hexdigest()
IMAGE = 'personaltaskboard:demo'
PROOF_IMAGE = 'personaltaskboard:demo-proof'
URL = 'https://localhost:7443'
UID = '1654'


def engine(*args, check=True, capture=False):
    return subprocess.run(['container', *args], cwd=ROOT, check=check,
                          capture_output=capture, text=True)


def inspect(kind, name):
    args = ('volume', 'inspect', name) if kind == 'volume' else ('inspect', name)
    result = engine(*args, check=False, capture=True)
    if result.returncode:
        return None
    values = json.loads(result.stdout)
    return values[0] if values else None


def owned(metadata):
    config = metadata.get('configuration', metadata)
    return config.get('labels', {}).get(OWNER_KEY) == OWNER


def private_file(path):
    path = Path(path).absolute()
    if path.is_symlink() or not path.is_file() or path.stat().st_mode & 0o077:
        raise RuntimeError('Expected an owner-only regular file: ' + str(path))
    return path


def private_json(path, value):
    path.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    if path.parent.is_symlink() or path.parent.stat().st_mode & 0o077:
        raise RuntimeError('Demo configuration directory must be private')
    with tempfile.NamedTemporaryFile(mode='w', dir=path.parent, delete=False) as target:
        temporary = Path(target.name)
        try:
            os.chmod(temporary, 0o600)
            json.dump(value, target, indent=2)
            target.write('\n')
            target.flush()
            os.fsync(target.fileno())
        except BaseException:
            temporary.unlink(missing_ok=True)
            raise
    os.replace(temporary, path)


def source_settings(args):
    source = json.loads(private_file(args.config).read_text())
    administrator = source.get('Security', {}).get('Administrator', {})
    principal = args.administrator or administrator.get('UserPrincipal')
    if not principal or principal.count('@') != 1 or any(c.isspace() for c in principal):
        raise RuntimeError('Set Security.Administrator.UserPrincipal or pass --administrator your@email')
    google = private_file(source['Security']['Google']['ClientFile'])
    endpoint = source['Kestrel']['Endpoints']['LocalHttps']
    certificate = private_file(endpoint['Certificate']['Path'])
    key = private_file(endpoint['Certificate']['KeyPath'])
    binding = None
    state = Path(source['Storage']['StateDirectory'])
    pin = state / 'keys' / 'administrator-binding.json'
    if pin.exists():
        candidate = json.loads(private_file(pin).read_text())
        if candidate.get('UserPrincipal', '').casefold() == principal.casefold() and candidate.get('Issuer') == 'https://accounts.google.com':
            binding = candidate
    config = {
        'Hosting': {'ListenerMode': 'Container'},
        'Security': {'CanonicalOrigin': URL, 'Google': {'ClientFile': '/run/ptb-demo/google.json'},
                     'Administrator': {'UserPrincipal': principal}},
        'Kestrel': {'Endpoints': {'LocalHttps': {'Url': 'https://0.0.0.0:7443',
                    'Certificate': {'Path': '/run/ptb-demo/localhost.pem', 'KeyPath': '/run/ptb-demo/localhost.key'}}}},
        'Storage': {'StateDirectory': '/data'}
    }
    for optional in ('Visibility', 'OAuth'):
        if optional in source:
            config[optional] = source[optional]
    return principal, google, certificate, key, binding, config


def build():
    subprocess.run(['npm', 'ci', '--prefix', 'src/Kanban.Web', '--ignore-scripts'], cwd=ROOT, check=True)
    subprocess.run(['npm', 'run', 'build', '--prefix', 'src/Kanban.Web'], cwd=ROOT, check=True)
    shutil.copytree(ROOT / 'src/Kanban.Web/dist', ROOT / 'src/Kanban.Server/wwwroot', dirs_exist_ok=True)
    subprocess.run([sys.executable, str(ROOT / 'src/Build/test_container_context.py')], cwd=ROOT, check=True)
    stack = json.loads((ROOT / 'src/Build/stack.json').read_text())
    revision = subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=ROOT, text=True).strip()
    (ROOT / 'work').mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='demo-build-', dir=ROOT / 'work') as directory:
        prepare_context(ROOT, directory)
        common = ['--progress', 'plain', '--platform', 'linux/arm64', '--cpus', '2', '--memory', '2G',
               '-f', str(Path(directory) / 'Dockerfile'), '--build-arg', 'SDK_IMAGE=' + stack['sdkImage'],
               '--build-arg', 'RUNTIME_IMAGE=' + stack['runtimeImage'],
               '--label', 'org.opencontainers.image.revision=' + revision,
               '--label', 'io.personaltaskboard.source-dirty=' + str(bool(subprocess.check_output(['git', 'status', '--porcelain'], cwd=ROOT))).lower(),
               ]
        engine('build', *common, '--target', 'build', '-t', PROOF_IMAGE, directory)
        engine('build', *common, '-t', IMAGE, directory)


def ensure_volume(name, size):
    metadata = inspect('volume', name)
    if metadata is None:
        engine('volume', 'create', '--label', OWNER_KEY + '=' + OWNER, '-s', size, name)
        metadata = inspect('volume', name)
    if not metadata or not owned(metadata):
        raise RuntimeError('Refusing to use an unrelated volume: ' + name)


def provision(name, directory, values):
    principal, google, certificate, key, binding, config = values
    with tempfile.TemporaryDirectory(prefix='seed-', dir=directory) as seed:
        seed = Path(seed)
        for source, target in ((google, 'google.json'), (certificate, 'localhost.pem'), (key, 'localhost.key')):
            shutil.copyfile(source, seed / target)
            os.chmod(seed / target, 0o600)
        private_json(seed / 'settings.json', config)
        if binding:
            private_json(seed / 'administrator-binding.json', binding)
        if ',' in str(seed):
            raise RuntimeError('Apple mount paths cannot contain commas')
        # One-shot permission provisioning only. The application runs non-root with zero capabilities.
        script = '''umask 077
mkdir -p /private /data/keys
chown 0:0 /private /data /data/keys
chmod 700 /private /data /data/keys
for file in settings.json google.json localhost.pem localhost.key; do
  cp /seed/$file /private/$file
  chown 0:0 /private/$file
  chmod 600 /private/$file
  chown 1654:1654 /private/$file
done
if test ! -e /data/keys/administrator-binding.json && test -e /seed/administrator-binding.json; then
  test ! -e /data/db/kanban.db || exit 86
  cp /seed/administrator-binding.json /data/keys/administrator-binding.json
  chmod 600 /data/keys/administrator-binding.json
  chown 1654:1654 /data/keys/administrator-binding.json
fi
chown 1654:1654 /private /data /data/keys
'''
        engine('run', '--rm', '--name', name + '-provision-' + os.urandom(3).hex(), '--read-only',
               '--uid', '0', '--gid', '0', '--cap-drop', 'ALL', '--cap-add', 'CHOWN',
               '--cap-add', 'DAC_OVERRIDE', '--cap-add', 'FOWNER', '--cpus', '1', '--memory', '256M',
               '--mount', f'type=bind,source={seed},target=/seed,readonly',
               '--mount', f'type=volume,source={name}-private,target=/private',
               '--mount', f'type=volume,source={name}-data,target=/data',
               '--entrypoint', '/bin/sh', IMAGE, '-ec', script)
    private_json(directory / 'manifest.json', {'certificate': str(certificate), 'administrator': principal})


def verify_volume(name):
    if engine('image', 'inspect', PROOF_IMAGE, check=False, capture=True).returncode:
        raise RuntimeError('Run demo.py build to create the separate test image first')
    volume = name + '-proof-' + os.urandom(4).hex()
    engine('volume', 'create', '--label', OWNER_KEY + '=' + OWNER, '-s', '256M', volume)
    try:
        engine('run', '--rm', '--read-only', '--uid', '0', '--cap-drop', 'ALL', '--cap-add', 'CHOWN',
               '--cpus', '1', '--memory', '256M', '--mount', f'type=volume,source={volume},target=/proof',
               '--entrypoint', '/bin/sh', IMAGE, '-ec', 'chmod 700 /proof; chown 1654:1654 /proof')
        engine('run', '--rm', '--read-only', '--uid', UID, '--gid', UID, '--cap-drop', 'ALL',
               '--cpus', '2', '--memory', '512M', '--mount', 'type=tmpfs,target=/tmp,size=64M,mode=1777',
               '--mount', f'type=volume,source={volume},target=/proof', '--env', 'TMPDIR=/proof',
               '--entrypoint', 'dotnet', PROOF_IMAGE,
               '/source/src/Tests/Kanban.Tests/bin/Release/net10.0/Kanban.Tests.dll', '--sqlite-proof')
        print('PASS real SQLite concurrency/restart proof on an Apple ext4 named volume; demo data was not mounted')
    finally:
        metadata = inspect('volume', volume)
        if metadata and owned(metadata):
            engine('volume', 'delete', volume, check=False)


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, request, response, code, message, headers, newurl):
        return None


def http_client(directory):
    manifest = json.loads(private_file(directory / 'manifest.json').read_text())
    context = ssl.create_default_context(cafile=str(private_file(manifest['certificate'])))
    return urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect(), urllib.request.HTTPSHandler(context=context))


def probe(directory, path):
    try:
        with http_client(directory).open(URL + path, timeout=2) as response:
            return response.status, response.read()
    except urllib.error.HTTPError as error:
        return error.code, b''


def wait_live(directory):
    for _ in range(100):
        try:
            code, body = probe(directory, '/health/live')
            if code == 200 and body == b'live':
                return
        except (OSError, urllib.error.URLError):
            pass
        time.sleep(.2)
    raise RuntimeError('Demo did not become live. Inspect only its logs with: container logs personaltaskboard-demo')


def check(name, directory):
    metadata = inspect('container', name)
    if not metadata or not owned(metadata):
        raise RuntimeError('Owned demo container not found')
    config = metadata['configuration']
    assert config['readOnly'] and config['capDrop'] == ['ALL'] and not config.get('capAdd')
    assert len(config['publishedPorts']) == 1 and config['publishedPorts'][0]['hostAddress'] == '127.0.0.1'
    assert config['resources']['cpus'] == 2 and config['resources']['memoryInBytes'] == 512 * 1024 * 1024
    assert engine('exec', name, 'id', '-u', capture=True).stdout.strip() == UID
    marker = '.demo-check-' + os.urandom(4).hex()
    engine('exec', name, 'sh', '-ec',
           'for dir in /app /run/ptb-demo; do if touch "$dir/$1" 2>/dev/null; then rm -f "$dir/$1"; exit 1; fi; done; touch "/data/$1"; rm "/data/$1"',
           'check', marker)
    assert engine('exec', name, 'stat', '-c', '%a:%u', '/run/ptb-demo/google.json', capture=True).stdout.strip() == '600:' + UID
    status = engine('exec', name, 'cat', '/proc/1/status', capture=True).stdout
    fields = dict(line.split(':', 1) for line in status.splitlines() if ':' in line)
    assert all(int(fields[field].strip(), 16) == 0 for field in ('CapInh', 'CapPrm', 'CapEff', 'CapBnd', 'CapAmb'))
    assert probe(directory, '/health/live')[0] == 200
    root_status, root_body = probe(directory, '/')
    assert root_status == 200 and b'PersonalTaskBoard' in root_body
    ready = probe(directory, '/health/ready')[0]
    assert probe(directory, '/api/v1/boards')[0] == (401 if ready == 200 else 503)
    print('PASS trusted HTTPS, real authentication, UID 1654, zero capabilities, read-only root, bounded resources, loopback publication')
    print('Ready: ' + ('yes' if ready == 200 else 'pending Administrator binding/restart'))
    return ready


def main():
    os.umask(0o077)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('command', choices=('up', 'build', 'restart', 'stop', 'down', 'status', 'check', 'verify-volume'))
    parser.add_argument('--config', type=Path, default=ROOT / 'data/local-settings.json')
    parser.add_argument('--administrator', help='Google UserPrincipal, e.g. your@email')
    parser.add_argument('--name', default='personaltaskboard-demo')
    parser.add_argument('--no-build', action='store_true', help='Use the previously built demo image')
    parser.add_argument('--recreate', action='store_true', help='Recreate only this demo container; preserve volumes')
    args = parser.parse_args()
    if not re.fullmatch('[a-z][a-z0-9-]{0,48}', args.name):
        parser.error('Use a short lowercase container name')
    if not shutil.which('container'):
        raise RuntimeError('Install Apple Containers, then run container system start --enable-kernel-install')
    engine('system', 'status', capture=True)
    directory = ROOT / 'data/demo' / args.name
    metadata = inspect('container', args.name)
    if metadata and not owned(metadata):
        raise RuntimeError('Refusing to change an unrelated container: ' + args.name)
    if args.command == 'verify-volume':
        verify_volume(args.name)
        return
    if args.command == 'build':
        build()
        return
    if args.command in ('stop', 'down'):
        if metadata:
            engine('stop', args.name, check=False, capture=True)
            if args.command == 'down':
                engine('delete', args.name)
        print('Demo stopped; database, keys and private volumes preserved.')
        return
    if args.command == 'status':
        print('Demo container: ' + ('present' if metadata else 'not created'))
        if metadata:
            try:
                print('Ready: ' + str(probe(directory, '/health/ready')[0] == 200))
            except (OSError, urllib.error.URLError):
                print('Ready: no (stopped or unreachable)')
        print(URL)
        return
    if args.command == 'check':
        check(args.name, directory)
        return
    if args.command == 'restart':
        if not metadata:
            raise RuntimeError('Run demo.py up first')
        engine('stop', args.name, check=False, capture=True)
        engine('start', args.name)
    elif metadata and args.no_build and not args.recreate:
        engine('start', args.name, check=False, capture=True)
    else:
        values = source_settings(args)
        if not args.no_build:
            build()
        if engine('image', 'inspect', IMAGE, check=False, capture=True).returncode:
            raise RuntimeError('Build the demo image before using --no-build')
        if metadata:
            engine('stop', args.name, check=False, capture=True)
            engine('delete', args.name)
        with socket.socket() as sock:
            if sock.connect_ex(('127.0.0.1', 7443)) == 0:
                raise RuntimeError('Port 7443 is in use. Stop the other local host; this script never stops unrelated services.')
        for ancestor in (ROOT / 'data', ROOT / 'data/demo', directory):
            if ancestor.is_symlink():
                raise RuntimeError('Demo state must not use symbolic links')
        directory.mkdir(parents=True, exist_ok=True, mode=0o700)
        ensure_volume(args.name + '-data', '1G')
        ensure_volume(args.name + '-private', '64M')
        provision(args.name, directory, values)
        engine('run', '--name', args.name, '--label', OWNER_KEY + '=' + OWNER, '--detach',
               '--uid', UID, '--gid', UID, '--read-only', '--cap-drop', 'ALL', '--cpus', '2', '--memory', '512M',
               '--ulimit', 'nofile=1024:1024', '--ulimit', 'nproc=128:128',
               '--mount', 'type=tmpfs,target=/tmp,size=64M,mode=1777',
               '--mount', f'type=volume,source={args.name}-data,target=/data',
               '--mount', f'type=volume,source={args.name}-private,target=/run/ptb-demo,readonly',
               '--env', 'KANBAN_CONFIG_FILE=/run/ptb-demo/settings.json',
               '--publish', '127.0.0.1:7443:7443', IMAGE)
    wait_live(directory)
    ready = check(args.name, directory)
    print('Open ' + URL + ('/setup' if ready == 200 else '/auth/login?returnUrl=/setup'))
    if ready != 200:
        print('Sign in with the configured Administrator principal, then run: python3 src/Build/demo.py restart')


if __name__ == '__main__':
    try:
        main()
    except (RuntimeError, KeyError, ValueError, OSError, subprocess.CalledProcessError, AssertionError) as error:
        print('Demo setup failed: ' + str(error), file=sys.stderr)
        sys.exit(1)
