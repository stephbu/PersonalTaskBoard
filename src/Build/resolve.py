#!/usr/bin/env python3
"""Resolve one coherent stable, supported LTS stack; fail closed on discovery failure."""
import datetime, hashlib, json, pathlib, subprocess, urllib.request
root = pathlib.Path(__file__).resolve().parents[2]
def get(url):
    return json.loads(subprocess.check_output(['curl','--fail','--silent','--show-error','--location',url]))
def image(repo, tag):
    body=subprocess.check_output(['curl','--fail','--silent','--show-error','--location','-H','Accept: application/vnd.docker.distribution.manifest.list.v2+json, application/vnd.oci.image.index.v1+json',f'https://mcr.microsoft.com/v2/dotnet/{repo}/manifests/{tag}'])
    digest='sha256:'+hashlib.sha256(body).hexdigest()
    return f'mcr.microsoft.com/dotnet/{repo}:{tag}@{digest}'
index='https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json'
channels=get(index)['releases-index']
c=max((x for x in channels if x['release-type']=='lts' and x['support-phase'] in ('active','maintenance') and x['eol-date']>datetime.date.today().isoformat()),key=lambda x:tuple(map(int,x['channel-version'].split('.'))))
r=get(c['releases.json'])
release=next(x for x in r['releases'] if any(s['version']==c['latest-sdk'] for s in x.get('sdks',[])))
sdk=next(x for x in release['sdks'] if x['version']==c['latest-sdk'])
meta={'source':index,'resolvedUtc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'channel':c['channel-version'],'targetFramework':'net'+c['channel-version'],'sdk':sdk['version'],'runtime':release['aspnetcore-runtime']['version'],'sdkImage':image('sdk',sdk['version']),'runtimeImage':image('aspnet',release['aspnetcore-runtime']['version']),'sdkFiles':sdk['files'],'sourceRevision':subprocess.check_output(['git','rev-parse','HEAD'],cwd=root,text=True).strip()}
(root/'src/Build/stack.json').write_text(json.dumps(meta,indent=2)+'\n')
(root/'global.json').write_text(json.dumps({'sdk':{'version':meta['sdk'],'rollForward':'disable','allowPrerelease':False}},indent=2)+'\n')
(root/'src/Directory.Build.props').write_text(f'<Project><PropertyGroup><TargetFramework>{meta["targetFramework"]}</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><TreatWarningsAsErrors>true</TreatWarningsAsErrors><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile></PropertyGroup></Project>\n')
print(json.dumps({k:v for k,v in meta.items() if k!='sdkFiles'},indent=2))
