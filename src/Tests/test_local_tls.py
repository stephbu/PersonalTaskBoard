"""Isolated checks for local certificate setup; never changes host trust."""
import importlib.util
import contextlib
import io
import json
import os
from pathlib import Path
import socket
import ssl
import shutil
import subprocess
import tempfile
import threading
import unittest
from unittest import mock

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('local_tls', ROOT / 'src/Build/local-tls.py')
tls = importlib.util.module_from_spec(spec)
spec.loader.exec_module(tls)


class LocalTlsTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='ptb-local-tls-')
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.cert, self.key = tls.paths(self.root)

    def test_prepare_reuses_existing_files_and_rejects_partial_pair(self):
        fingerprint, created = tls.prepare(self.cert, self.key)
        self.assertTrue(created)
        before = (self.cert.read_bytes(), self.key.read_bytes())
        self.assertEqual(self.cert.stat().st_mode & 0o777, 0o600)
        self.assertEqual(self.key.stat().st_mode & 0o777, 0o600)
        self.assertEqual(tls.prepare(self.cert, self.key), (fingerprint, False))
        self.assertEqual((self.cert.read_bytes(), self.key.read_bytes()), before)
        self.key.unlink()
        with self.assertRaisesRegex(ValueError, 'Only one'):
            tls.prepare(self.cert, self.key)
        self.assertEqual(self.cert.read_bytes(), before[0])

    def test_reads_private_configured_paths_and_rejects_public_settings(self):
        config = self.root / 'settings.json'
        config.write_text(json.dumps({'Kestrel': {'Endpoints': {'LocalHttps': {'Certificate': {
            'Path': str(self.cert), 'KeyPath': str(self.key)}}}}}))
        config.chmod(0o600)
        self.assertEqual(tls.paths(self.root, config), (self.cert, self.key))
        config.chmod(0o644)
        with self.assertRaisesRegex(ValueError, 'owner-only'):
            tls.paths(self.root, config)

    def test_ca_signed_certificate_is_validated_and_passed_to_vscode(self):
        self.cert.parent.mkdir(parents=True, mode=0o700)
        ca, ca_key = self.root / 'ca.pem', self.root / 'ca.key'
        request, extensions = self.root / 'request.pem', self.root / 'extensions.cnf'
        extensions.write_text('subjectAltName=DNS:localhost\nextendedKeyUsage=serverAuth\nbasicConstraints=critical,CA:FALSE\n')
        tls.openssl('req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '1',
                    '-subj', '/CN=Test CA', '-addext', 'basicConstraints=critical,CA:TRUE',
                    '-keyout', ca_key, '-out', ca)
        tls.openssl('req', '-new', '-newkey', 'rsa:2048', '-nodes', '-subj', '/CN=localhost',
                    '-keyout', self.key, '-out', request)
        tls.openssl('x509', '-req', '-in', request, '-CA', ca, '-CAkey', ca_key, '-CAcreateserial',
                    '-days', '1', '-extfile', extensions, '-out', self.cert)
        for path in (ca, ca_key, self.cert, self.key):
            path.chmod(0o600)
        self.assertTrue(tls.validate(self.cert, self.key, ca))
        with self.assertRaises(subprocess.CalledProcessError):
            tls.validate(self.cert, self.key)
        with self.assertRaisesRegex(ValueError, 'CA trust must be configured explicitly'):
            tls.trust(self.cert, self.key, ca)
        config = self.root / 'settings.json'
        config.write_text(json.dumps({'LocalTls': {'CertificateAuthority': str(ca)}}))
        config.chmod(0o600)
        self.assertEqual(tls.authority_path(self.root, self.cert, config), ca)
        with mock.patch.dict(os.environ, {'NODE_EXTRA_CA_CERTS': ''}), \
             mock.patch.object(tls.shutil, 'which', return_value='/usr/bin/code'), \
             mock.patch.object(tls.subprocess, 'run', wraps=tls.subprocess.run) as run, \
             contextlib.redirect_stdout(io.StringIO()):
            original = run._mock_wraps
            run.side_effect = lambda args, **kwargs: mock.Mock(returncode=0) if args[0] == 'code' else original(args, **kwargs)
            tls.vscode(self.cert, self.key, self.root, ca)
            call = next(call for call in run.call_args_list if call.args[0][0] == 'code')
            self.assertEqual(call.kwargs['env']['NODE_EXTRA_CA_CERTS'], str(ca))

    def test_prepare_cli_uses_custom_settings_without_replacing_files(self):
        config = self.root / 'settings.json'
        config.write_text(json.dumps({'Kestrel': {'Endpoints': {'LocalHttps': {'Certificate': {
            'Path': str(self.cert), 'KeyPath': str(self.key)}}}}}))
        config.chmod(0o600)
        command = ['python3', str(ROOT / 'src/Build/local-tls.py'), 'prepare', '--config', str(config)]
        created = subprocess.run(command, capture_output=True, text=True, check=True)
        before = (self.cert.read_bytes(), self.key.read_bytes())
        reused = subprocess.run(command, capture_output=True, text=True, check=True)
        self.assertIn('Created localhost certificate', created.stdout)
        self.assertIn('Reused localhost certificate', reused.stdout)
        self.assertEqual((self.cert.read_bytes(), self.key.read_bytes()), before)

    def test_rejects_symlink_and_mismatched_key(self):
        tls.prepare(self.cert, self.key)
        other_cert, other_key = self.root / 'other/cert.pem', self.root / 'other/key.pem'
        tls.prepare(other_cert, other_key)
        with self.assertRaisesRegex(ValueError, 'do not match'):
            tls.validate(self.cert, other_key)
        other_cert.unlink()
        other_cert.symlink_to(self.cert)
        with self.assertRaisesRegex(ValueError, 'regular file'):
            tls.validate(other_cert, other_key)

    def test_rejects_certificate_for_another_host(self):
        self.cert.parent.mkdir(parents=True, mode=0o700)
        tls.openssl('req', '-x509', '-newkey', 'rsa:2048', '-sha256', '-nodes', '-days', '1',
                    '-subj', '/CN=example.invalid', '-addext', 'subjectAltName=DNS:example.invalid',
                    '-keyout', self.key, '-out', self.cert)
        self.cert.chmod(0o600)
        self.key.chmod(0o600)
        with self.assertRaises(subprocess.CalledProcessError):
            tls.validate(self.cert, self.key)

    def test_refuses_a_certificate_file_containing_private_key_material(self):
        tls.prepare(self.cert, self.key)
        with self.cert.open('ab') as public:
            public.write(self.key.read_bytes())
        with self.assertRaisesRegex(ValueError, 'exactly one public'):
            tls.validate(self.cert, self.key)

    def test_trust_requires_confirmation_and_targets_user_localhost(self):
        tls.prepare(self.cert, self.key)
        with mock.patch.object(tls.sys, 'platform', 'darwin'), \
             mock.patch('builtins.input', return_value='no'), \
             mock.patch.object(tls.subprocess, 'run', wraps=tls.subprocess.run) as run, \
             contextlib.redirect_stdout(io.StringIO()):
            tls.trust(self.cert, self.key)
            self.assertFalse(any(call.args[0][0] == 'security' for call in run.call_args_list))
        real_openssl = tls.openssl
        with mock.patch.object(tls.sys, 'platform', 'darwin'), \
             mock.patch('builtins.input', return_value='trust'), \
             mock.patch.object(tls, 'openssl', side_effect=real_openssl), \
             mock.patch.object(tls.subprocess, 'run', wraps=tls.subprocess.run) as run, \
             contextlib.redirect_stdout(io.StringIO()):
            def execute(args, **kwargs):
                if args[0] == 'security':
                    return mock.Mock(returncode=0)
                return original(args, **kwargs)
            original = run._mock_wraps
            run.side_effect = execute
            tls.trust(self.cert, self.key)
            commands = [call.args[0] for call in run.call_args_list if call.args[0][0] == 'security']
            self.assertEqual(commands[0], ['security', 'add-trusted-cert', '-r', 'trustRoot',
                                          '-p', 'ssl', '-s', 'localhost', str(self.cert)])
            self.assertEqual(commands[1], ['security', 'verify-cert', '-c', str(self.cert),
                                          '-p', 'ssl', '-s', 'localhost', '-L'])

    def test_vscode_passes_public_certificate_without_replacing_existing_ca(self):
        tls.prepare(self.cert, self.key)
        with mock.patch.dict(os.environ, {'NODE_EXTRA_CA_CERTS': '/existing/ca.pem'}), \
             mock.patch.object(tls.shutil, 'which', return_value='/usr/bin/code'), \
             mock.patch.object(tls.subprocess, 'run', wraps=tls.subprocess.run) as run:
            with self.assertRaisesRegex(ValueError, 'already set'):
                tls.vscode(self.cert, self.key, self.root)
            self.assertFalse(any(call.args[0][0] == 'code' for call in run.call_args_list))
        with mock.patch.dict(os.environ, {'NODE_EXTRA_CA_CERTS': ''}), \
             mock.patch.object(tls.shutil, 'which', return_value='/usr/bin/code'), \
             mock.patch.object(tls.subprocess, 'run', wraps=tls.subprocess.run) as run, \
             contextlib.redirect_stdout(io.StringIO()):
            def execute(args, **kwargs):
                if args[0] == 'code':
                    return mock.Mock(returncode=0)
                return original(args, **kwargs)
            original = run._mock_wraps
            run.side_effect = execute
            tls.vscode(self.cert, self.key, self.root)
            call = next(call for call in run.call_args_list if call.args[0][0] == 'code')
            self.assertEqual(call.kwargs['env']['NODE_EXTRA_CA_CERTS'], str(self.cert))

    def test_probe_verifies_the_live_server_certificate(self):
        tls.prepare(self.cert, self.key)
        context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        context.load_cert_chain(self.cert, self.key)
        with socket.socket() as listener:
            listener.bind(('127.0.0.1', 0))
            listener.listen()
            listener.settimeout(5)
            def serve():
                with listener.accept()[0] as client:
                    with context.wrap_socket(client, server_side=True):
                        pass
            thread = threading.Thread(target=serve)
            thread.start()
            with mock.patch.object(tls, 'PORT', listener.getsockname()[1]), \
                 contextlib.redirect_stdout(io.StringIO()):
                tls.probe(self.cert, self.key)
            thread.join(timeout=5)
            self.assertFalse(thread.is_alive())

    def test_probe_rejects_a_different_server_certificate(self):
        tls.prepare(self.cert, self.key)
        other_cert, other_key = self.root / 'other/cert.pem', self.root / 'other/key.pem'
        tls.prepare(other_cert, other_key)
        context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        context.load_cert_chain(other_cert, other_key)
        with socket.socket() as listener:
            listener.bind(('127.0.0.1', 0))
            listener.listen()
            listener.settimeout(5)
            def serve():
                with listener.accept()[0] as client:
                    try:
                        with context.wrap_socket(client, server_side=True):
                            pass
                    except ssl.SSLError:
                        pass
            thread = threading.Thread(target=serve)
            thread.start()
            with mock.patch.object(tls, 'PORT', listener.getsockname()[1]):
                with self.assertRaises(ssl.SSLError):
                    tls.probe(self.cert, self.key)
            thread.join(timeout=5)
            self.assertFalse(thread.is_alive())

    @unittest.skipUnless(shutil.which('node'), 'Node is not installed')
    def test_node_can_use_the_public_certificate_without_disabling_tls(self):
        tls.prepare(self.cert, self.key)
        context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        context.load_cert_chain(self.cert, self.key)
        with socket.socket() as listener:
            listener.bind(('127.0.0.1', 0))
            listener.listen()
            listener.settimeout(10)
            def serve():
                for _ in range(2):
                    with listener.accept()[0] as client:
                        try:
                            with context.wrap_socket(client, server_side=True) as secured:
                                secured.recv(4096)
                                secured.sendall(b'HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok')
                        except ssl.SSLError:
                            pass
            thread = threading.Thread(target=serve)
            thread.start()
            env = os.environ.copy()
            for name in ('NODE_EXTRA_CA_CERTS', 'NODE_TLS_REJECT_UNAUTHORIZED', 'NODE_OPTIONS'):
                env.pop(name, None)
            script = ("require('https').get({hostname:'localhost',family:4,port:Number(process.argv[1])},"
                      "r=>{r.resume();r.on('end',()=>process.exit(r.statusCode===200?0:1))})"
                      ".on('error',()=>process.exit(1))")
            command = ['node', '-e', script, str(listener.getsockname()[1])]
            self.assertNotEqual(subprocess.run(command, env=env, timeout=10).returncode, 0)
            env['NODE_EXTRA_CA_CERTS'] = str(self.cert)
            self.assertEqual(subprocess.run(command, env=env, timeout=10).returncode, 0)
            thread.join(timeout=10)
            self.assertFalse(thread.is_alive())


if __name__ == '__main__':
    unittest.main()
