#!/usr/bin/env python3
"""Prepare private localhost host configuration; never infers an owner from sign-in."""
import argparse
import json
import os
from pathlib import Path

root=Path(__file__).resolve().parents[2]
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('--owner-subject', help='Explicit verified Google subject from /setup/identity')
parser.add_argument('--owner-name', help='Operator-chosen owner display label')
parser.add_argument('--administrator-principal', help='Preferred: verified Google UserPrincipal, e.g. your@gmail.com')
args=parser.parse_args()
if args.administrator_principal and (args.owner_subject or args.owner_name):
    parser.error('Choose UserPrincipal or the legacy explicit subject binding, not both.')
if args.administrator_principal:
    principal=args.administrator_principal
    if len(principal)>320 or principal.count('@')!=1 or principal.startswith('@') or principal.endswith('@') or any(c.isspace() or ord(c)<32 for c in principal):
        parser.error('Invalid Administrator UserPrincipal.')
if bool(args.owner_subject)!=bool(args.owner_name):
    parser.error('Owner subject and label must be supplied together.')
if args.owner_subject and (len(args.owner_subject)>255 or any(ord(c)<32 for c in args.owner_subject)):
    parser.error('Invalid owner subject.')
state=root/'data'
if state.is_symlink():
    parser.error('data must not be a symbolic link.')
state.mkdir(mode=0o700,exist_ok=True)
if state.stat().st_mode & 0o077:
    parser.error('data must have private permissions (0700).')
path=state/'local-settings.json'
if path.exists():
    if path.is_symlink() or path.stat().st_mode & 0o077:
        parser.error('Existing config must be a private regular file.')
    config=json.loads(path.read_text())
else:
    config={
        'Security': {'CanonicalOrigin':'https://localhost:7443','Google':{'ClientFile':str(state/'secrets/google-client.json')}},
        'Storage':{'StateDirectory':str(state/'runtime')},
        'Kestrel':{'Endpoints':{'LocalHttps':{'Url':'https://localhost:7443','Certificate':{
            'Path':str(state/'certs/localhost.pem'),'KeyPath':str(state/'certs/localhost.key')}}}}
    }
if args.owner_subject:
    binding={'PrincipalName':args.owner_name,'Issuer':'https://accounts.google.com','Subject':args.owner_subject}
    old=config['Security'].get('Administrator')
    if old and old!=binding:
        parser.error('Refusing to replace an existing owner binding.')
    config['Security']['Administrator']=binding
if args.administrator_principal:
    binding={'UserPrincipal':args.administrator_principal}
    old=config['Security'].get('Administrator')
    if old and old!=binding:
        parser.error('Refusing to replace an existing owner binding; explicit transfer is required.')
    config['Security']['Administrator']=binding
# Atomically publish private configuration without following destination links.
temporary=state/('local-settings-'+os.urandom(8).hex()+'.tmp')
fd=os.open(temporary,os.O_WRONLY|os.O_CREAT|os.O_EXCL,0o600)
try:
    with os.fdopen(fd,'w') as output:
        json.dump(config,output,indent=2)
        output.write('\n')
        output.flush()
        os.fsync(output.fileno())
    os.replace(temporary,path)
finally:
    if temporary.exists(): temporary.unlink()
print('Private localhost configuration prepared. Owner binding '+('explicitly configured.' if args.owner_subject or args.administrator_principal else 'unchanged; discovery grants no board access.'))
