#!/usr/bin/env python3
import hashlib,json,pathlib,platform,tarfile,subprocess
root=pathlib.Path(__file__).resolve().parents[2]
m=json.loads((root/'src/Build/stack.json').read_text())
rid={'Darwin':'osx','Linux':'linux'}[platform.system()]+'-'+{'arm64':'arm64','aarch64':'arm64','x86_64':'x64'}[platform.machine()]
f=next(f for f in m['sdkFiles'] if f['rid']==rid and f['name'].endswith('.tar.gz'))
dest=root/'.dotnet'; dest.mkdir(exist_ok=True)
a=dest/'sdk.tar.gz'; subprocess.run(['curl','-fSL',f['url'],'-o',str(a)],check=True)
if hashlib.sha512(a.read_bytes()).hexdigest().lower()!=f['hash'].lower(): raise SystemExit('SDK hash mismatch')
with tarfile.open(a) as t: t.extractall(dest,filter='data')
a.unlink()
