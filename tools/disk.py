"""What the worktrees and scratch folders take on the disks, and what of it can go (#3189).

    python tools/disk.py                 lists it, deletes nothing
    python tools/disk.py clean           clears what the rules below call finished
    python tools/disk.py auto on|off     lets the build queue run `clean` by itself, twice a day (off until someone turns it on)

Rules of `clean`:
  finished   a worktree whose pull request is merged, with nothing uncommitted and no commit that GitHub lacks, no program
             in it and no change for DISK_IDLE_DAYS (2): removed. Its branch stays on GitHub, its test_output goes to
             DISK_ARCHIVE (without the scratch user:// folders) and is deleted after DISK_ARCHIVE_DAYS (30).
             The same after DISK_BUILD_DAYS (4) for a copy of main to compare with: no commit of its own, nothing uncommitted.
  idle       any other worktree without a change for DISK_BUILD_DAYS (4): its build output goes, one build brings it back.
  scripts    before anything goes, every script and note in the scratch folders and in a finished worktree's test_output is
             copied to DISK_SCRIPTS, for good: a tool nobody committed is a few KB, and is still there when it is missed.
Never touched: a worktree with files git ignores that no build makes (a GPX ride, export_presets.cfg), the main checkout, the worktrees the Claude app made (.claude/worktrees: Settings > Storage clears those),
a worktree that `git worktree lock` protects, and whatever lies behind a junction (map data on another drive).
"""
import concurrent.futures as futures
import json
import os
import shutil
import subprocess
import sys
import time

DAY = 86400
IDLE = float(os.environ.get('DISK_IDLE_DAYS', 2)) * DAY
BUILD = float(os.environ.get('DISK_BUILD_DAYS', 4)) * DAY
KEEP = float(os.environ.get('DISK_ARCHIVE_DAYS', 30)) * DAY
ARCHIVE = os.environ.get('DISK_ARCHIVE', 'E:/UnitSportSwitzerland/archive/worktrees')
SCRIPTS = os.environ.get('DISK_SCRIPTS', 'E:/UnitSportSwitzerland/archive/scripts')
SCRATCH = os.environ.get('DISK_SCRATCH', 'E:/UnitSportSwitzerland/scratch')
STATE = os.environ.get('DISK_STATE', os.path.expanduser('~/.unitsport-disk'))
LIMIT = float(os.environ.get('DISK_SECONDS', 60))   # of measuring; what is not measured by then says so

SCRIPT = {'.py', '.sh', '.ps1', '.cs', '.csproj', '.js', '.mjs', '.ts', '.gd', '.gdshader', '.go', '.rs', '.md'}
SCRIPT_MAX = 256 << 10   # a bigger one is generated
MADE = {'.godot', '.mono', 'bin', 'obj', 'test_output', 'terrain_chunks', 'terrain_chunks_temp', 'terrain_chunks_png', '__pycache__', 'node_modules',
        'android', 'build', 'export', 'graphify-out', '.vs', '.idea', '.serena', '.venv', 'venv', 'site-packages', 'userdata', 'app_userdata'}


def git(tree, *args):
    r = subprocess.run(['git', '--no-optional-locks', '-C', tree, *args], capture_output=True, text=True, encoding='utf-8', errors='replace')
    if r.returncode:
        raise OSError(r.stderr.strip()[:200])
    return r.stdout


def same_path(p):
    return os.path.normcase(os.path.abspath(p))


def worktrees(root):
    found = []
    for block in git(root, 'worktree', 'list', '--porcelain').split('\n\n'):
        lines = dict(l.partition(' ')[::2] for l in block.splitlines())
        if 'worktree' in lines:
            found.append({'path': lines['worktree'], 'branch': lines.get('branch', '')[len('refs/heads/'):], 'locked': 'locked' in lines,
                          'head': lines.get('HEAD', '')})
    return found   # the main checkout is first


def merged(root):
    """Branch -> the commits its merged pull requests ended on. DISK_MERGED is a file with gh's answer, for the test."""
    said = os.environ.get('DISK_MERGED')
    if said:
        with open(said, encoding='utf-8') as f:
            rows = json.load(f)
    else:
        r = subprocess.run(['gh', 'pr', 'list', '--state', 'merged', '--limit', '3000', '--json', 'headRefName,headRefOid'],
                           cwd=root, capture_output=True, text=True, encoding='utf-8')
        if r.returncode:
            raise SystemExit(f'[disk] GitHub does not answer, nothing done: {r.stderr.strip()[:200]}')
        rows = json.loads(r.stdout)
    heads = {}
    for row in rows:
        heads.setdefault(row['headRefName'], set()).add(row['headRefOid'])
    return heads


def used_folders():
    """The folders programs run in, and their command lines."""
    import psutil
    folders, lines = [], []
    for p in psutil.process_iter(['cmdline']):
        try:
            folders.append(same_path(p.cwd()))
        except (psutil.Error, OSError):
            pass
        lines.append(' '.join(p.info['cmdline'] or []).replace('/', '\\').lower() if os.name == 'nt' else ' '.join(p.info['cmdline'] or []))
    return folders, lines


def in_use(path, used):
    p = same_path(path)
    folders, lines = used
    return any(f == p or f.startswith(p + os.sep) for f in folders) or any(
        l.endswith(p) or any(p + c in l for c in (os.sep, '"', "'", ' ')) for l in lines)


def is_link(e):
    return e.is_symlink() or bool(getattr(e.stat(follow_symlinks=False), 'st_file_attributes', 0) & 0x400)


def measure(path, until):
    """Bytes this folder alone holds (a hard-linked file counts for its share), newest change, whole or cut short."""
    size, newest, stack = 0, 0, [path]
    while stack:
        if time.time() > until:
            return size, newest, False
        try:
            entries = list(os.scandir(stack.pop()))
        except OSError:
            continue
        for e in entries:
            try:
                if is_link(e):
                    continue
                if e.is_dir(follow_symlinks=False):
                    stack.append(e.path)
                    continue
                st = e.stat(follow_symlinks=False)
                if st.st_size > 1 << 20 and '.godot' in e.path:
                    st = os.stat(e.path)   # Windows' folder listing does not say how many names a file has
                size += st.st_size // max(1, st.st_nlink)
                newest = max(newest, st.st_mtime)
            except OSError:
                pass
    return size, newest, True


def last_change(w):
    """When someone last worked in it: its git index and HEAD, its tracked and output folders. No full walk."""
    path, times = w['path'], []
    with open(path + '/.git', encoding='utf-8') as f:
        gitdir = f.read().strip()[len('gitdir: '):]
    for p in (gitdir + '/HEAD', gitdir + '/logs/HEAD', path + '/test_output', path + '/test_output/tests', path + '/.godot/mono/temp/bin/Debug',
              path + '/.godot/mono/temp/obj/Debug', path):
        try:
            times.append(os.stat(p).st_mtime)
        except OSError:
            pass
    return max(times, default=time.time())


def personal(path):
    """The first file git ignores that no build or run makes: `git status` does not show it, and GitHub does not have it."""
    for f in git(path, 'ls-files', '-z', '--others', '--ignored', '--exclude-standard', '--directory').split('\0'):
        parts = f.rstrip('/').split('/')
        if f and not MADE.intersection(parts) and parts[-1] != 'terrain_location.json' \
                and not f.endswith(('.log', '.tmp', '.pyc', '.translation', '.swp')) and not link_at(os.path.join(path, f.rstrip('/'))):
            return f
    return ''


def judge(w, heads, used, now):
    """finished, idle or in work, and why."""
    try:
        if w['locked']:
            return 'kept', 'locked'
        if in_use(w['path'], used):
            return 'kept', 'a program runs in it'
        age = now - last_change(w)
        why = 'its pull request is not merged' if w['branch'] not in heads else ''
        if why and age > BUILD and not git(w['path'], 'rev-list', '-1', 'HEAD', '--not', 'origin/main').strip() \
                and not git(w['path'], 'status', '--porcelain').strip() and not personal(w['path']):
            return 'finished', f'holds nothing main lacks, last change {age / DAY:.0f} days ago'
        if not why and age < IDLE:
            why = f'changed {age / 3600:.0f} h ago'
        if not why and git(w['path'], 'status', '--porcelain').strip():
            why = 'uncommitted files'
        if not why and w['head'] not in heads[w['branch']] and git(w['path'], 'rev-list', '-1', 'HEAD', '--not', '--remotes').strip():
            why = 'commits GitHub does not have'
        if not why and personal(w['path']):
            why = f'{personal(w["path"])} is ignored by git and only here'
        if not why:
            return 'finished', f'merged, last change {age / DAY:.0f} days ago'
        return ('idle', f'{why}, last change {age / DAY:.0f} days ago') if age > BUILD else ('kept', why)
    except OSError as x:
        return 'kept', f'not readable: {x}'


def builds(path):
    """The build output in a worktree: Godot's, and each .NET project's bin and obj."""
    found = [os.path.join(path, '.godot', 'mono')]
    for top in ('tools', 'tests', 'src'):
        for folder, names, files in os.walk(os.path.join(path, top)):
            names[:] = [n for n in names if n != 'node_modules' and not link_at(os.path.join(folder, n))]
            if any(f.endswith('.csproj') for f in files):
                found += [os.path.join(folder, n) for n in ('bin', 'obj') if n in names]
                names[:] = [n for n in names if n not in ('bin', 'obj')]
    return [f for f in found if os.path.isdir(f) and not link_at(f)]


def link_at(path):
    st = os.lstat(path)
    return os.path.islink(path) or bool(getattr(st, 'st_file_attributes', 0) & 0x400)


def remove_folder(path):
    """Everything in a folder, a junction as the link it is: what it leads to stays."""
    for e in list(os.scandir(path)):
        if is_link(e):
            os.rmdir(e.path) if os.name == 'nt' and os.path.isdir(e.path) else os.unlink(e.path)
        elif e.is_dir(follow_symlinks=False):
            remove_folder(e.path)
        else:
            try:
                os.unlink(e.path)
            except PermissionError:
                os.chmod(e.path, 0o666)   # git's own files are read-only
                os.unlink(e.path)
    os.rmdir(path)


def save_scripts(folder, name):
    """Copies the scripts and notes under a folder to DISK_SCRIPTS/<name>, the new and the changed ones; how many."""
    n = 0
    for at, names, files in os.walk(folder):
        if '.git' in files or '.git' in names or 'project.godot' in files:   # a worktree, a clone or an exported copy
            names[:] = []
            continue
        names[:] = [x for x in names if x not in MADE and not link_at(os.path.join(at, x))]
        for f in files:
            if os.path.splitext(f)[1].lower() not in SCRIPT:
                continue
            source = os.path.join(at, f)
            target = os.path.join(SCRIPTS, name, os.path.relpath(source, folder))
            st = os.stat(source)
            if st.st_size > SCRIPT_MAX or os.path.exists(target) and int(os.stat(target).st_mtime) == int(st.st_mtime):
                continue
            os.makedirs(os.path.dirname(target), exist_ok=True)
            shutil.copy2(source, target)
            n += 1
    return n


def save_scratch():
    n = 0
    for e in list(os.scandir(SCRATCH)) if os.path.isdir(SCRATCH) else []:
        try:
            if e.is_dir(follow_symlinks=False) and not is_link(e):
                n += save_scripts(e.path, e.name)
        except OSError as x:   # its session is at work in it: the next clean gets the rest
            print(f'[disk] scripts of {e.path}: stopped, {x}', flush=True)
    print(f'[disk] {n} new or changed scratch scripts saved in {SCRIPTS}', flush=True)


def archive(w):
    out = os.path.join(w['path'], 'test_output')
    if not os.path.isdir(out) or link_at(out):
        return
    save_scripts(out, os.path.basename(w['path']))
    to = os.path.join(ARCHIVE, time.strftime('%Y-%m-%d ') + os.path.basename(w['path']))
    n = 0
    for folder, names, files in os.walk(out):
        names[:] = [x for x in names if x != 'userdata' and not link_at(os.path.join(folder, x))]
        for f in files:
            target = os.path.join(to, os.path.relpath(os.path.join(folder, f), out))
            os.makedirs(os.path.dirname(target), exist_ok=True)
            shutil.copy2(os.path.join(folder, f), target)
            n += 1
    if n:
        os.utime(to)   # its age counts from today


def free(drive):
    return shutil.disk_usage(drive).free / 1e9


def drives(trees):
    return sorted({os.path.splitdrive(os.path.abspath(w['path']))[0] + '/' for w in trees})


def clean(root, trees, verdicts, used):
    before = {d: free(d) for d in drives(trees)}
    save_scratch()
    for w, (kind, why) in zip(trees, verdicts):
        try:
            if kind == 'finished':
                archive(w)
                remove_folder(w['path'])
                print(f'[disk] removed {w["path"]} ({why})', flush=True)
            elif kind == 'idle':
                for folder in builds(w['path']):
                    remove_folder(folder)
                print(f'[disk] build output of {w["path"]} removed ({why})', flush=True)
        except OSError as x:
            print(f'[disk] {w["path"]}: stopped, {x}', flush=True)
    git(root, 'worktree', 'prune')
    seed = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'lib', 'import_seed.py')
    if os.path.isfile(seed):   # assets imported since the last time, now held once
        subprocess.run([sys.executable, seed, '--share', root])
    if os.path.isdir(ARCHIVE):
        for e in list(os.scandir(ARCHIVE)):
            if e.is_dir(follow_symlinks=False) and not is_link(e) and time.time() - e.stat().st_mtime > KEEP:
                remove_folder(e.path)
                print(f'[disk] archive {e.name} removed, older than {KEEP / DAY:.0f} days', flush=True)
    for d, was in before.items():
        print(f'[disk] {d} {was:.0f} -> {free(d):.0f} GB free', flush=True)


def report(trees, verdicts, until):
    with futures.ThreadPoolExecutor(6) as pool:
        sizes = list(pool.map(lambda w: measure(w['path'], until), trees))
    for kind, title in (('finished', 'Finished worktrees: clean removes them'), ('idle', 'Idle worktrees: clean removes their build output'),
                        ('kept', 'Kept')):
        rows = sorted(((s, w, why) for s, w, (k, why) in zip(sizes, trees, verdicts) if k == kind), key=lambda r: -r[0][0])
        print(f'\n{title}: {len(rows)}, {sum(r[0][0] for r in rows) / 1e9:.1f} GB{"" if all(r[0][2] for r in rows) else " or more"}')
        for (size, _, whole), w, why in rows if kind != 'kept' else rows[:8]:
            print(f'  {size / 1e9:5.2f}{" " if whole else "+"} GB  {w["path"]}  {why}')
    if os.path.isdir(SCRATCH):
        old = [e for e in os.scandir(SCRATCH) if e.is_dir(follow_symlinks=False) and not is_link(e) and time.time() - e.stat().st_mtime > 7 * DAY]
        print(f'\nScratch folders without a change at their top for a week: {len(old)} in {SCRATCH} (yours to delete, clean never does)')
        print('  ' + ', '.join(sorted(e.name for e in old)))


def main():
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__))) if not os.environ.get('DISK_ROOT') else os.environ['DISK_ROOT']
    what = sys.argv[1] if len(sys.argv) > 1 else 'list'
    if what == 'auto':
        os.makedirs(STATE, exist_ok=True)
        flag = os.path.join(STATE, 'auto')
        if sys.argv[2:] == ['on']:
            open(flag, 'w').close()
        elif sys.argv[2:] == ['off'] and os.path.exists(flag):
            os.remove(flag)
        print(f'[disk] the automatic clean is {"on" if os.path.exists(flag) else "off"}')
        return 0
    if what not in ('list', 'clean'):
        print(__doc__)
        return 2
    if os.environ.get('DISK_LOW'):
        import psutil
        psutil.Process().nice(psutil.IDLE_PRIORITY_CLASS if os.name == 'nt' else 19)
    trees = worktrees(root)[1:]
    trees = [w for w in trees if '/.claude/worktrees/' not in w['path'].replace('\\', '/') and os.path.isdir(w['path'])]
    # a worktree inside another one's folder goes with neither
    paths = [same_path(w['path']) for w in trees]
    trees = [w for w, p in zip(trees, paths) if not any(q.startswith(p + os.sep) for q in paths)]
    heads, used, now = merged(root), used_folders(), time.time()
    with futures.ThreadPoolExecutor(6) as pool:
        verdicts = list(pool.map(lambda w: judge(w, heads, used, now), trees))
    for d in drives(trees):
        print(f'[disk] {d} {free(d):.0f} GB free')
    if what == 'clean':
        clean(root, trees, verdicts, used)
    else:
        report(trees, verdicts, time.time() + LIMIT)
    return 0


if __name__ == '__main__':
    sys.exit(main())
