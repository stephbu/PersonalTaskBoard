"""Create an explicit source allowlist before handing any files to a container engine."""
import pathlib
import shutil

PROJECTS = ('Kanban.Application', 'Kanban.Storage.Sqlite', 'Kanban.Server', 'Tests/Kanban.Tests')
FORBIDDEN_SUFFIXES = ('.env', '.pfx', '.p12', '.pem', '.key', '.db', '.sqlite', '.sqlite3')
SKIP_DIRECTORIES = {'bin', 'obj', 'node_modules', 'dist', '.git', '.aws', '.ssh', 'data', 'certs', 'acme', '__pycache__'}

def copy_input(root, destination, source, relative):
    # Reject links before resolving/reading their targets, including parent directories.
    current = source
    while current != root:
        if current.is_symlink():
            raise ValueError('symlink not allowed in container input: ' + str(source.relative_to(root)))
        current = current.parent
    target = destination / relative
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target)

def prepare_context(root, destination, *, sdk_runner=False):
    root, destination = pathlib.Path(root), pathlib.Path(destination)
    def copy(source, relative):
        copy_input(root, destination, source, relative)
    for relative in ('global.json', 'PersonalTaskBoard.sln', 'src/Directory.Build.props', 'src/Build/dotnet-build.sh', '.dockerignore',
                     'docs/contracts/human-v2.openapi.json'):
        copy(root / relative, relative)
    if sdk_runner:
        copy(root / 'src/Build/linux-sdk.sh', 'linux-sdk.sh')
    else:
        copy(root / 'src/Deploy/Dockerfile', 'Dockerfile')
    for project in PROJECTS:
        base = root / 'src' / project
        for source in base.rglob('*'):
            relative = source.relative_to(base)
            if set(relative.parts) & SKIP_DIRECTORIES or 'wwwroot' in relative.parts:
                continue
            if source.suffix in ('.cs', '.csproj') or source.name == 'packages.lock.json':
                copy(source, source.relative_to(root))
    # Vite cleans dist for each build. The host webroot may contain older hashed bundles.
    assets = root / 'src/Kanban.Web/dist'
    if assets.parent.is_symlink() or assets.is_symlink():
        raise ValueError('symlink not allowed in frontend output path')
    if not (assets / 'index.html').is_file():
        raise ValueError('Missing frontend output. Run npm run build --prefix src/Kanban.Web first.')
    for source in assets.rglob('*'):
        relative = source.relative_to(assets)
        if source.is_symlink():
            raise ValueError('symlink not allowed in static assets')
        if not source.is_file():
            continue
        if (set(relative.parts) & SKIP_DIRECTORIES or any(part.startswith('.') for part in relative.parts)
                or source.name.endswith(FORBIDDEN_SUFFIXES)
                or any(suffix in source.name for suffix in ('.db-', '.sqlite-', '.sqlite3-'))):
            continue
        # Vite output only; arbitrary local documents/configuration are not image inputs.
        if source.suffix not in ('.html', '.js', '.css', '.svg', '.png', '.jpg', '.jpeg', '.webp', '.ico', '.woff', '.woff2'):
            continue
        copy(source, pathlib.Path('src/Kanban.Server/wwwroot') / relative)

    # These are allowlisted public build inputs, never operational secrets.
    # Do not let an operator's private umask make published static assets root-only.
    destination.chmod(0o755)
    for staged in destination.rglob('*'):
        staged.chmod(0o755 if staged.is_dir() else 0o644)

if __name__ == '__main__':
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('destination', type=pathlib.Path, help='new, nonexistent staging directory')
    arguments = parser.parse_args()
    destination = arguments.destination.resolve()
    destination.mkdir(parents=True, exist_ok=False)
    try:
        prepare_context(pathlib.Path(__file__).resolve().parents[2], destination)
    except BaseException:
        shutil.rmtree(destination)
        raise
    print(destination)
