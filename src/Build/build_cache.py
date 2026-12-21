"""Private, project-local dependency caches. Never mount a user profile."""
import os
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[2]


def private_dir(parent, name):
    path = parent / name
    if path.is_symlink():
        raise ValueError(f'Refusing linked build directory: {path}')
    path.mkdir(mode=0o700, exist_ok=True)
    if path.stat().st_uid != os.getuid() or path.stat().st_mode & 0o022:
        raise ValueError(f'Unsafe build directory ownership or permissions: {path}')
    return path


def frontend_install():
    npm = private_dir(private_dir(private_dir(ROOT, 'work'), 'cache'), 'npm')
    subprocess.run(['npm', 'ci', '--prefix', 'src/Kanban.Web', '--ignore-scripts',
                    '--cache', str(npm), '--prefer-offline'], cwd=ROOT, check=True)


if __name__ == '__main__':
    frontend_install()
