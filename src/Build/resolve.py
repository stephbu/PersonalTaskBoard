#!/usr/bin/env python3
"""Resolve one coherent stable, supported LTS stack, rechecking upstream at most weekly."""
import argparse, datetime, hashlib, json, pathlib, subprocess, sys
root = pathlib.Path(__file__).resolve().parents[2]
MAX_AGE = datetime.timedelta(days=7)
class Unavailable(Exception):
    """Upstream could not be reached or did not return metadata."""
def fetch(url, *options):
    try:
        return subprocess.check_output(['curl','--fail','--silent','--show-error','--location','--connect-timeout','10','--max-time','120',*options,url])
    except subprocess.CalledProcessError as error:
        raise Unavailable(f'Could not fetch {url}') from error
def get(url):
    body=fetch(url)
    try:
        return json.loads(body)
    except ValueError as error:
        raise Unavailable(f'Invalid metadata from {url}') from error
def image(repo, tag):
    body=fetch(f'https://mcr.microsoft.com/v2/dotnet/{repo}/manifests/{tag}','-H','Accept: application/vnd.docker.distribution.manifest.list.v2+json, application/vnd.oci.image.index.v1+json')
    platforms={(entry['platform']['os'],entry['platform']['architecture']) for entry in json.loads(body)['manifests']}
    if not {('linux','amd64'),('linux','arm64')} <= platforms:
        raise SystemExit(f'Missing required architectures for {repo}:{tag}')
    digest='sha256:'+hashlib.sha256(body).hexdigest()
    return f'mcr.microsoft.com/dotnet/{repo}:{tag}@{digest}'
def discover():
    index='https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json'
    channels=get(index)['releases-index']
    c=max((x for x in channels if x['release-type']=='lts' and x['support-phase'] in ('active','maintenance') and x['eol-date']>datetime.date.today().isoformat()),key=lambda x:tuple(map(int,x['channel-version'].split('.'))))
    r=get(c['releases.json'])
    release=next(x for x in r['releases'] if any(s['version']==c['latest-sdk'] for s in x.get('sdks',[])))
    sdk=next(x for x in release['sdks'] if x['version']==c['latest-sdk'])
    runtime=release['aspnetcore-runtime']['version']
    variant='-azurelinux3.0-distroless-extra'
    runtime_image=image('aspnet',c['channel-version']+variant)
    if runtime_image.split('@')[1] != image('aspnet',runtime+variant).split('@')[1]:
        raise SystemExit('ASP.NET distroless channel does not match the selected LTS release')
    return {'source':index,'resolvedUtc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'channel':c['channel-version'],'targetFramework':'net'+c['channel-version'],'sdk':sdk['version'],'runtime':runtime,
            'sdkImage':image('sdk',sdk['version']),
            'runtimeImage':runtime_image,
            'provisionImage':image('runtime-deps',runtime),
            'sdkFiles':sdk['files'],'sourceRevision':subprocess.check_output(['git','rev-parse','HEAD'],cwd=root,text=True).strip()}

def recorded_stack():
    path=root/'src/Build/stack.json'
    return json.loads(path.read_text()) if path.exists() else None

def is_fresh(recorded, now):
    stamp=root/'.dotnet/stack-checked'
    for value in (stamp.read_text(errors='replace').strip() if stamp.exists() else None, recorded.get('resolvedUtc')):
        try:
            age=now-datetime.datetime.fromisoformat(value)
        except (TypeError, ValueError):
            continue
        if datetime.timedelta() <= age <= MAX_AGE:
            return True
    return False

def write_if_changed(path, content):
    if path.exists() and path.read_text()==content:
        return
    temporary=path.with_name(path.name+'.tmp')
    temporary.write_text(content)
    temporary.replace(path)

def record(meta, recorded):
    volatile=('resolvedUtc','sourceRevision')
    if recorded and {k:v for k,v in recorded.items() if k not in volatile}=={k:v for k,v in meta.items() if k not in volatile}:
        meta=recorded
        print(f'.NET stack unchanged: SDK {meta["sdk"]}, runtime {meta["runtime"]}.')
    else:
        print(json.dumps({k:v for k,v in meta.items() if k!='sdkFiles'},indent=2))
    write_if_changed(root/'global.json',json.dumps({'sdk':{'version':meta['sdk'],'rollForward':'disable','allowPrerelease':False}},indent=2)+'\n')
    write_if_changed(root/'src/Directory.Build.props',f'<Project><PropertyGroup><TargetFramework>{meta["targetFramework"]}</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><TreatWarningsAsErrors>true</TreatWarningsAsErrors><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile></PropertyGroup></Project>\n')
    # Last, so an interrupted update is not mistaken for a recent resolution.
    write_if_changed(root/'src/Build/stack.json',json.dumps(meta,indent=2)+'\n')

def main(argv=None):
    parser=argparse.ArgumentParser(description=__doc__,allow_abbrev=False)
    parser.add_argument('--refresh',action='store_true',help='check upstream now and fail if unavailable')
    refresh=parser.parse_args(argv).refresh
    recorded=recorded_stack()
    now=datetime.datetime.now(datetime.timezone.utc)
    if not refresh and recorded and is_fresh(recorded, now):
        print(f'Using recorded .NET SDK {recorded["sdk"]}; checked within {MAX_AGE.days} days (--refresh to check now).')
        return
    try:
        meta=discover()
    except Unavailable as error:
        if refresh or not recorded:
            raise SystemExit(str(error))
        print(f'WARNING: {error}. Using recorded .NET SDK {recorded["sdk"]}, which may be out of date.',file=sys.stderr)
        return
    record(meta, recorded)
    stamp=root/'.dotnet/stack-checked'
    stamp.parent.mkdir(exist_ok=True)
    stamp.write_text(now.isoformat()+'\n')

if __name__=='__main__':
    main()
