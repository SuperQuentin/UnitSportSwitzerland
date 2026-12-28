"""Fills a worktree's Godot import cache from the other worktrees (#2819), no Godot started.

An imported asset depends on its file and its .import settings only, and most of an import is Godot scanning the project.
So each one this worktree lacks is copied from a worktree that holds the same two files and imported them: the MD5 Godot
noted is its file's, and the result is no older than its .import.

On one drive the copy is a hard link (#3189): 924 MB of textures per worktree, held once. Godot writes a new file and
renames it over the old one, so an import here never changes another worktree's file. The notes are real copies: their
date says when this worktree's results were last known to be right.

    python tools/lib/import_seed.py [worktree]      exit 0: the cache is complete, 3: Godot has files left to import
    python tools/lib/import_seed.py --share         every worktree's identical results become one file per drive
"""
import hashlib
import itertools
import os
import re
import shutil
import subprocess
import sys
import time

SCRIPTS = ('.cs', '.gd', '.gdshader', '.gdshaderinc')   # Godot writes a .uid beside each, as UidFilesTests asks
QUIET = float(os.environ.get('SHARE_QUIET', 300))   # seconds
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


def stale(tree, path, files):
    """The asset has changed since its results were made (a checkout, a merge). Only a file younger than its note is read."""
    source, note = os.path.join(tree, path[:-len('.import')]), os.path.join(tree, files[-1])
    if not os.path.isfile(source) or os.path.getmtime(source) <= os.path.getmtime(note):
        return False
    raw = data(source)
    return not raw.startswith(b'version https://git-lfs') and f'source_md5="{hashlib.md5(raw).hexdigest()}"' not in text(note)


def same(donor, tree, path, files):
    """The donor has the same asset and settings, and its results are of them, not of older ones it has yet to import."""
    if text(os.path.join(donor, path)) != text(os.path.join(tree, path)):
        return False
    source = path[:-len('.import')]
    raw = data(os.path.join(donor, source))
    if f'source_md5="{hashlib.md5(raw).hexdigest()}"' not in text(os.path.join(donor, files[-1])):
        return False
    # the note, which Godot writes after the results: a linked result keeps the date of the import it comes from
    return content(raw) == content(data(os.path.join(tree, source))) and \
        os.path.getmtime(os.path.join(donor, files[-1])) >= os.path.getmtime(os.path.join(donor, path))


def copy(donor, tree, name, link=False):
    to = os.path.join(tree, name)
    os.makedirs(os.path.dirname(to), exist_ok=True)
    part = f'{to}.{os.getpid()}.part'
    try:
        if not link:
            raise OSError
        os.link(os.path.join(donor, name), part)
    except OSError:   # another drive, or a file system without links
        shutil.copyfile(os.path.join(donor, name), part)
    try:
        os.replace(part, to)
    finally:
        if os.path.exists(part):
            os.remove(part)


def worktrees(tree):
    return [w[len('worktree '):] for w in git(tree, 'worktree', 'list', '--porcelain').splitlines() if w.startswith('worktree ')]


def drive(tree):
    return os.stat(tree).st_dev


def share(tree):
    """Links the results that several worktrees of a drive hold: the same note, so the same file and the same result."""
    drives = {}
    for w in worktrees(tree):
        if os.path.isdir(os.path.join(w, '.godot/imported')):
            drives.setdefault(drive(w), []).append(os.path.join(w, '.godot/imported'))
    mine = drive(tree)
    for d in sorted(drives, key=lambda d: d != mine):
        share_folders(drives[d])
    return 0


def share_folders(folders):
    twins, saved, links, busy = {}, 0, 0, 0
    for folder in folders:
        # results before their note: a worktree that imports right now is left alone, those of the last minutes too
        try:
            if time.time() - os.path.getmtime(folder) < QUIET:
                continue
            entries = list(os.scandir(folder))
        except OSError:
            continue
        results_of = {}
        for e in entries:
            m = re.match(r'(.*-[0-9a-f]{32})\.', e.name)
            if m and not e.name.endswith(('.md5', '.part')):
                results_of.setdefault(m.group(1), []).append((e.name, e.stat().st_size))
        for stem, names in results_of.items():
            if sum(size for _, size in names) >= 65536:   # smaller ones are not worth a link
                twins.setdefault((stem, tuple(sorted(names))), []).append(folder)
    for (stem, names), same_size in twins.items():
        notes = {}
        for folder in same_size if len(same_size) > 1 else ():
            note = text(os.path.join(folder, stem + '.md5'))
            if 'dest_md5' in note:
                notes.setdefault(note, []).append([os.path.join(folder, n) for n, _ in names])
        for note, paths in notes.items():
            alive = [(ps, sts) for ps in paths if (sts := stats_of(ps))]   # a worktree may be removed meanwhile
            paths, stats = [ps for ps, _ in alive], [sts for _, sts in alive]
            if all(st.st_ino == first.st_ino for sts in stats for st, first in zip(sts, stats[0])):
                continue
            # the one the others take is read: its bytes must be what its note says, whatever order Godot noted them in.
            # The most shared first, so that a new worktree joins the others
            order = sorted(range(len(paths)), key=lambda i: -stats[i][0].st_nlink)
            good = next((i for i in order if sound(paths[i], note)), None)
            for i, ps in enumerate(paths if good is not None else ()):
                for n, p in enumerate(ps):
                    if stats[i][n].st_ino == stats[good][n].st_ino:
                        continue
                    part = f'{p}.{os.getpid()}.part'
                    try:
                        os.link(paths[good][n], part)
                        os.replace(part, p)
                        links += 1
                        saved += stats[i][n].st_size if stats[i][n].st_nlink == 1 else 0
                    except OSError:   # open in a running game, or as many links as the drive allows
                        busy += 1
                        if os.path.exists(part):
                            os.remove(part)
    print(f'[import] {os.path.splitdrive(os.path.abspath(folders[0]))[0]} {links} files now shared, {saved / 1e9:.1f} GB freed'
          + (f', {busy} in use left as they are' if busy else ''), flush=True)


def stats_of(paths):
    try:
        return [os.stat(p) for p in paths]
    except OSError:
        return None


def sound(paths, note):
    wanted = re.search(r'dest_md5="([0-9a-f]{32})"', note)
    blobs = [data(p) for p in paths]
    return bool(wanted) and any(hashlib.md5(b''.join(o)).hexdigest() == wanted.group(1) for o in itertools.permutations(blobs))


def unseen(tree):
    """The files only Godot can finish (#2907): scripts without their .uid, assets without their .import."""
    files = set(git(tree, 'ls-files', '-z', '-co', '--exclude-standard').split('\0')) - {''}
    assets = {os.path.splitext(f[:-len('.import')])[1] for f in files if f.endswith('.import')}
    ignored = {'': os.path.isfile(os.path.join(tree, '.gdignore'))}

    def skipped(folder):
        if folder not in ignored:
            up, name = os.path.split(folder)
            ignored[folder] = skipped(up) or name.startswith('.') or os.path.isfile(os.path.join(tree, folder, '.gdignore'))
        return ignored[folder]

    def lacks(f):
        ext = os.path.splitext(f)[1]
        made = '.uid' if ext in SCRIPTS else '.import' if ext in assets else ''
        return made and not skipped(os.path.dirname(f)) and os.path.isfile(os.path.join(tree, f)) and not os.path.isfile(os.path.join(tree, f + made))

    return sorted(f for f in files if lacks(f))


def main():
    if sys.argv[1:2] == ['--share']:
        return share(sys.argv[2] if len(sys.argv) > 2 else '.')
    tree = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else '.')
    paths = git(tree, 'ls-files', '-z', '--', '*.import').split('\0')
    paths += git(tree, 'ls-files', '-z', '-o', '--exclude-standard', '--', 'assets').split('\0')
    paths = [p for p in paths if p.endswith('.import')]
    if not paths:
        print('[import] no imported asset known to git here')
        return 3
    missing = {p: files for p in paths if not complete(tree, files := results(tree, p)) or files and stale(tree, p, files)}
    new = unseen(tree)
    if not missing and not new and complete(tree, ['.godot/' + name for name in CACHES]):
        print('[import] the import cache is complete')
        return 0
    donors = [d for d in worktrees(tree) if os.path.isdir(os.path.join(d, '.godot/imported')) and not os.path.samefile(d, tree)]
    donors.sort(key=lambda d: drive(d) != drive(tree))
    copied, used = 0, []
    for donor in donors:
        if not missing:
            break
        for p in [p for p, files in missing.items() if complete(donor, files) and same(donor, tree, p, files)]:
            for f in missing.pop(p):
                copy(donor, tree, f, link=not f.endswith('.md5'))
            copied += 1
            if donor not in used:
                used.append(donor)
    # the game finds a moved asset or a C# resource type by these; one a little old is what every worktree runs with
    for name in CACHES:
        mine = '.godot/' + name
        have = [os.path.join(d, mine) for d in donors if os.path.isfile(os.path.join(d, mine))]
        if have and not os.path.isfile(os.path.join(tree, mine)):
            copy(max(have, key=os.path.getmtime)[:-len(mine)], tree, mine)
    if copied:   # guard.sh looks for the word "copied"
        print(f'[import] {copied} of {len(paths)} assets copied from {", ".join(used)}')
    if missing:
        print(f'[import] {len(missing)} left for Godot: {", ".join(sorted(missing)[:5])}{" ..." if len(missing) > 5 else ""}')
        return 3
    if new:
        print(f'[import] {len(new)} new for Godot, without .uid or .import: {", ".join(new[:5])}{" ..." if len(new) > 5 else ""}')
        return 3
    print('[import] the import cache is complete')
    return 0


if __name__ == '__main__':
    sys.exit(main())
