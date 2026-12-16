#!/usr/bin/env python3
"""Validate and privately stage a downloaded Google web-client registration."""
import argparse
import json
import os
from pathlib import Path
import sys

CALLBACK = 'https://localhost:7443/signin-google'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--client-json', required=True, type=Path)
    args = parser.parse_args()
    try:
        source = args.client_json
        if not source.is_absolute():
            raise ValueError('Use an absolute path to the downloaded JSON.')
        client = json.loads(source.read_text()).get('web', {})
        if not all(isinstance(client.get(key), str) and client[key].strip()
                   for key in ('client_id', 'client_secret')):
            raise ValueError('Expected a Google Web application client with ID and secret.')
        if CALLBACK not in client.get('redirect_uris', []):
            raise ValueError('Register the exact callback: ' + CALLBACK)
        root = Path(__file__).resolve().parents[2]
        directory = root / 'data' / 'secrets'
        # Refuse redirected credential destinations; never overwrite existing secrets.
        for path in (root / 'data', directory):
            if path.is_symlink():
                raise ValueError('Credential directories must not be symbolic links.')
            path.mkdir(mode=0o700, exist_ok=True)
            os.chmod(path, 0o700)
        target = directory / 'google-client.json'
        fd = os.open(target, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
        with os.fdopen(fd, 'w') as output:
            json.dump({'web': client}, output)
            output.write('\n')
        print('Validated Google registration; staged private file at data/secrets/google-client.json.')
        print('The Phase 3 host integration and real sign-in proof are still required.')
    except (OSError, ValueError, TypeError):
        # JSON parser exceptions and filesystem diagnostics may contain credential data.
        print('Registration could not be staged. Check the Web client JSON, exact callback, '
              'private directory permissions, and whether a staged file already exists.', file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
