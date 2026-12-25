"""Fills a worktree's Godot import cache from the other worktrees (#2819), no Godot started.

An imported asset depends on its file and its .import settings only, and most of an import is Godot scanning the project.
So each one this worktree lacks is copied from a worktree that holds the same two files and imported them: the MD5 Godot
noted is its file's, and the result is no older than its .import.

    python tools/lib/import_seed.py [worktree]      exit 0: the cache is complete, 3: Godot has assets left to import
"""
import hashlib
import os
import re
import shutil
import subprocess
import sys

CACHES = ('uid_cache.bin', 'global_script_class_cache.cfg', 'scene_groups_cache.cfg')


def git(tree, *args):
    r = subprocess.run(['git', '-C', tree, *args], capture_output=True, text=True, encoding='utf-8')
    return r.stdout if r.returncode == 0 else ''


def data(path):
    try:
        with open(path, 'rb') as f:
            return f.read()
    except OSError:
        return b''


def text(path):
    return data(path).decode('utf-8', 'replace').replace('\r\n', '\n')


def content(raw):
    """What a file is, a Git LFS stub being the file it stands for."""
    stub = re.match(rb'version https://git-lfs[^\n]*\noid sha256:([0-9a-f]{64})', raw[:200])
    return stub.group(1).decode() if stub else hashlib.sha256(raw).hexdigest()


def results(tree, path):
    """The files Godot makes of an asset, relative to the project, its .md5 note last; [] when it makes none."""
    m = re.search(r'^dest_files=\[(.*)\]', text(os.path.join(tree, path)), re.M)
    files = [f[len('res://'):] for f in re.findall(r'"(res://[^"]+)"', m.group(1))] if m else []
    source = path[:-len('.import')]
    note = f'{os.path.basename(source)}-{hashlib.md5(("res://" + source).encode()).hexdigest()}.md5'
    return files + ['.godot/imported/' + note] if files else []


def complete(tree, files):
    return all(os.path.isfile(os.path.join(tree, f)) for f in files)


def same(donor, tree, path, files):
    """The donor has the same asset and settings, and its results are of them, not of older ones it has yet to import."""
    if text(os.path.join(donor, path)) != text(os.path.join(tree, path)):
        return False
    source = path[:-len('.import')]
    raw = data(os.path.join(donor, source))
    if f'source_md5="{hashlib.md5(raw).hexdigest()}"' not in text(os.path.join(donor, files[-1])):
        return False
    settings = os.path.getmtime(os.path.join(donor, path))
    return content(raw) == content(data(os.path.join(tree, source))) and all(
        os.path.getmtime(os.path.join(donor, f)) >= settings for f in files)


def copy(donor, tree, name):
    to = os.path.join(tree, name)
    os.makedirs(os.path.dirname(to), exist_ok=True)
    part = f'{to}.{os.getpid()}.part'
    shutil.copyfile(os.path.join(donor, name), part)
    os.replace(part, to)


def main():
    tree = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else '.')
    paths = git(tree, 'ls-files', '-z', '--', '*.import').split('\0')
    paths += git(tree, 'ls-files', '-z', '-o', '--exclude-standard', '--', 'assets').split('\0')
    paths = [p for p in paths if p.endswith('.import')]
    if not paths:
        print('[import] no imported asset known to git here')
        return 3
    missing = {p: files for p in paths if not complete(tree, files := results(tree, p))}
    if not missing and complete(tree, ['.godot/' + name for name in CACHES]):
        print('[import] the import cache is complete')
        return 0
    trees = [w[len('worktree '):] for w in git(tree, 'worktree', 'list', '--porcelain').splitlines() if w.startswith('worktree ')]
    donors = [d for d in trees if os.path.isdir(os.path.join(d, '.godot/imported')) and not os.path.samefile(d, tree)]
    copied, used = 0, []
    for donor in donors:
        if not missing:
            break
        for p in [p for p, files in missing.items() if complete(donor, files) and same(donor, tree, p, files)]:
            for f in missing.pop(p):
                copy(donor, tree, f)
            copied += 1
            if donor not in used:
                used.append(donor)
    # the game finds a moved asset or a C# resource type by these; one a little old is what every worktree runs with
    for name in CACHES:
        mine = '.godot/' + name
        have = [os.path.join(d, mine) for d in donors if os.path.isfile(os.path.join(d, mine))]
        if have and not os.path.isfile(os.path.join(tree, mine)):
            copy(max(have, key=os.path.getmtime)[:-len(mine)], tree, mine)
    if copied:
        print(f'[import] {copied} of {len(paths)} assets copied from {", ".join(used)}')
    if missing:
        print(f'[import] {len(missing)} left for Godot: {", ".join(sorted(missing)[:5])}{" ..." if len(missing) > 5 else ""}')
        return 3
    print('[import] the import cache is complete')
    return 0


if __name__ == '__main__':
    sys.exit(main())
