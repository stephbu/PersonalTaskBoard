#!/usr/bin/env python3
"""Prepare and trust the localhost development certificate without disabling TLS."""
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

ROOT = Path(__file__).resolve().parents[2]
HOST = 'localhost'
PORT = 7443


def private_file(path):
    if path.is_symlink() or not path.is_file() or path.stat().st_mode & 0o077:
        raise ValueError(f'Expected an owner-only regular file: {path}')


def paths(root, config=None):
    config = config or root / 'data/local-settings.json'
    if config.is_symlink():
        raise ValueError('Configuration must not be a symbolic link.')
    if config.exists():
        private_file(config)
        endpoint = json.loads(config.read_text())['Kestrel']['Endpoints']['LocalHttps']['Certificate']
        certificate, key = Path(endpoint['Path']), Path(endpoint['KeyPath'])
    else:
        certificate, key = root / 'data/certs/localhost.pem', root / 'data/certs/localhost.key'
    if not certificate.is_absolute() or not key.is_absolute() or certificate == key:
        raise ValueError('Certificate and key must be distinct absolute paths.')
    return certificate, key


def authority_path(root, certificate, config=None):
    config = config or root / 'data/local-settings.json'
    if not config.exists():
        return certificate
    private_file(config)
    authority = json.loads(config.read_text()).get('LocalTls', {}).get('CertificateAuthority')
    if authority is None:
        return certificate
    authority = Path(authority)
    if not authority.is_absolute():
        raise ValueError('Certificate authority path must be absolute.')
    return authority


def openssl(*args):
    result = subprocess.run(['openssl', *map(str, args)], capture_output=True, check=True)
    return result.stdout


def validate(certificate, key, authority=None):
    authority = authority or certificate
    private_file(certificate)
    private_file(key)
    private_file(authority)
    if certificate.parent.is_symlink() or key.parent.is_symlink() or authority.parent.is_symlink():
        raise ValueError('Certificate directories must not be symbolic links.')
    pem = certificate.read_text()
    if not re.fullmatch(r'\s*-----BEGIN CERTIFICATE-----\s+[A-Za-z0-9+/=\s]+-----END CERTIFICATE-----\s*', pem):
        raise ValueError('Expected exactly one public PEM certificate, without a private key.')
    if not re.fullmatch(r'\s*-----BEGIN CERTIFICATE-----\s+[A-Za-z0-9+/=\s]+-----END CERTIFICATE-----\s*', authority.read_text()):
        raise ValueError('Expected exactly one public PEM authority certificate, without a private key.')
    der = ssl.PEM_cert_to_DER_cert(pem)
    openssl('verify', '-check_ss_sig', '-purpose', 'sslserver', '-verify_hostname', HOST,
            '-CAfile', authority, certificate)
    if openssl('x509', '-in', certificate, '-pubkey', '-noout') != openssl('pkey', '-in', key, '-pubout'):
        raise ValueError('The certificate and private key do not match.')
    return hashlib.sha256(der).hexdigest().upper()


def prepare(certificate, key):
    for path in (certificate, key):
        if path.is_symlink():
            raise ValueError('Certificate and key must not be symbolic links.')
    if certificate.exists() or key.exists():
        if not certificate.exists() or not key.exists():
            raise ValueError('Only one certificate file exists; refusing to replace either file.')
        return validate(certificate, key), False
    if certificate.parent != key.parent:
        raise ValueError('New certificate and key must share a private directory.')
    parent = certificate.parent
    if parent.is_symlink() or parent.parent.is_symlink():
        raise ValueError('Certificate directories must not be symbolic links.')
    parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    if parent.stat().st_mode & 0o077:
        raise ValueError('Certificate directory must have owner-only permissions.')
    with tempfile.TemporaryDirectory(prefix='.localhost-', dir=parent) as directory:
        staged_certificate, staged_key = Path(directory) / 'cert.pem', Path(directory) / 'key.pem'
        openssl('req', '-x509', '-newkey', 'rsa:3072', '-sha256', '-nodes', '-days', '365',
                '-subj', '/CN=localhost', '-addext', 'subjectAltName=DNS:localhost',
                '-addext', 'extendedKeyUsage=serverAuth', '-addext', 'basicConstraints=critical,CA:FALSE',
                '-keyout', staged_key, '-out', staged_certificate)
        staged_key.chmod(0o600)
        staged_certificate.chmod(0o600)
        fingerprint = validate(staged_certificate, staged_key)
        os.link(staged_key, key)
        try:
            os.link(staged_certificate, certificate)
        except BaseException:
            if key.exists() and os.path.samefile(staged_key, key):
                key.unlink()
            raise
    return fingerprint, True


def trust(certificate, key, authority=None):
    authority = authority or certificate
    validate(certificate, key, authority)
    if authority != certificate:
        raise ValueError('CA trust must be configured explicitly after reviewing its scope; see docs/copilot-agent-setup.md.')
    fingerprint = hashlib.sha256(ssl.PEM_cert_to_DER_cert(authority.read_text())).hexdigest().upper()
    if sys.platform != 'darwin':
        raise ValueError('Automatic trust is available on macOS only; see docs/windows-wslc.md for Windows.')
    print(f'Public trust certificate: {authority}\nSHA-256: {fingerprint}')
    print('This adds SSL trust for localhost to your macOS user Keychain. No private key is imported.')
    if input('Type trust to continue: ').strip() != 'trust':
        print('Trust unchanged.')
        return
    subprocess.run(['security', 'add-trusted-cert', '-r', 'trustRoot', '-p', 'ssl', '-s', HOST, str(authority)], check=True)
    subprocess.run(['security', 'verify-cert', '-c', str(certificate), '-p', 'ssl', '-s', HOST, '-L'], check=True)
    print('Keychain trust verified. Clients using a separate trust store may need additional configuration.')


def probe(certificate, key, authority=None):
    authority = authority or certificate
    expected = validate(certificate, key, authority)
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    context.load_verify_locations(cafile=str(authority))
    with socket.create_connection((HOST, PORT), timeout=3) as connection:
        with context.wrap_socket(connection, server_hostname=HOST) as secured:
            actual = hashlib.sha256(secured.getpeercert(binary_form=True)).hexdigest().upper()
    if actual != expected:
        raise ValueError('The running server uses a different certificate.')
    print('The running localhost server presents the configured certificate over verified HTTPS.')


def vscode(certificate, key, root, authority=None):
    authority = authority or certificate
    validate(certificate, key, authority)
    if os.environ.get('NODE_EXTRA_CA_CERTS'):
        raise ValueError('NODE_EXTRA_CA_CERTS is already set; combine public CA certificates explicitly instead of replacing it.')
    if not shutil.which('code'):
        raise ValueError("VS Code 'code' command not found; install it from the VS Code Command Palette.")
    env = os.environ.copy()
    env['NODE_EXTRA_CA_CERTS'] = str(authority)
    print('Quit all VS Code instances first; an existing instance may not inherit the certificate.', flush=True)
    subprocess.run(['code', str(root)], env=env, check=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('command', choices=('prepare', 'trust', 'probe', 'vscode'))
    parser.add_argument('--config', type=Path, help='Private settings file (defaults to data/local-settings.json)')
    args = parser.parse_args()
    if args.config is not None and not args.config.exists():
        parser.error('The specified settings file does not exist.')
    os.umask(0o077)
    try:
        certificate, key = paths(ROOT, args.config)
        authority = authority_path(ROOT, certificate, args.config)
        if args.command == 'prepare':
            if authority != certificate:
                fingerprint, created = validate(certificate, key, authority), False
            else:
                fingerprint, created = prepare(certificate, key)
            print(('Created' if created else 'Reused') + f' localhost certificate: {certificate}\nSHA-256: {fingerprint}')
            print('The private key remains local. Run the trust command explicitly before using a browser.')
        elif args.command == 'trust':
            trust(certificate, key, authority)
        elif args.command == 'probe':
            probe(certificate, key, authority)
        else:
            vscode(certificate, key, ROOT, authority)
    except (ValueError, TypeError, KeyError, OSError, EOFError, subprocess.CalledProcessError, ssl.SSLError) as error:
        print('Local TLS setup failed: ' + str(error), file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
