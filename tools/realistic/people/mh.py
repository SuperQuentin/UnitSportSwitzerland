"""MakeHuman's CC0 base mesh read as plain text (#309): the mesh, its groups, joints, targets, weights and fitted clothes.

Nothing of MakeHuman's own code is used or run. Source folder: see fetch notes in docs/notes/avatar/realistic-people.md.
"""
import json
import os
import numpy as np


class Base:
    def __init__(self, src):
        self.src = src
        self.data = src + '/mh/makehuman/data/'
        self.v, self.vt, self.groups = read_obj(self.data + '3dobjs/base.obj')
        self.n = len(self.v)
        self.cache = {}
        w = json.load(open(self.data + 'rigs/default_weights.mhw', encoding='utf-8'))['weights']
        self.weights = {k: (np.array([r[0] for r in rows], int), np.array([r[1] for r in rows])) for k, rows in w.items()}

    def target(self, name):
        if name not in self.cache:
            d = np.zeros((self.n, 3))
            # (a whole-body target is 400 KB of text: kept parsed beside the source)
            kept = self.src + '/cache/' + name.replace('/', '_') + '.npy'
            if os.path.exists(kept):
                self.cache[name] = np.load(kept)
                return self.cache[name]
            for line in open(self.data + 'targets/' + name + '.target', encoding='utf-8'):
                p = line.split()
                if len(p) == 4 and p[0][0] != '#':
                    d[int(p[0])] = [float(x) for x in p[1:]]
            os.makedirs(self.src + '/cache', exist_ok=True)
            np.save(kept, d)
            self.cache[name] = d
        return self.cache[name]

    def joint(self, shape, name):
        ids = sorted({c[0] for f in self.groups['joint-' + name] for c in f})
        return shape[ids].mean(0)

    def weight(self, *prefixes):
        """The summed weight of every bone whose name starts with one of the prefixes."""
        w = np.zeros(self.n)
        for k, (i, x) in self.weights.items():
            if k.startswith(prefixes):
                np.add.at(w, i, x)
        return w


def read_obj(path):
    v, vt, groups, g = [], [], {}, 'all'
    for line in open(path, encoding='utf-8'):
        p = line.split()
        if not p:
            continue
        if p[0] == 'v':
            v.append([float(x) for x in p[1:4]])
        elif p[0] == 'vt':
            vt.append([float(x) for x in p[1:3]])
        elif p[0] == 'g':
            g = p[1] if len(p) > 1 else 'all'
        elif p[0] == 'f':
            groups.setdefault(g, []).append([tuple(int(y) - 1 for y in (c.split('/') + ['1'])[:2]) for c in p[1:]])
    return np.array(v), np.array(vt), groups


class Fitted:
    """A .mhclo thing (hair, shoes, brows): each vertex on three of the base's vertices and an offset, so it follows any shape."""

    def __init__(self, folder, name):
        self.scale, rows, on, obj, mat = {}, [], False, name + '.obj', None
        for line in open(f'{folder}/{name}.mhclo', encoding='utf-8'):
            p = line.split()
            if not p or p[0][0] == '#':
                continue
            if p[0] in ('x_scale', 'y_scale', 'z_scale'):
                self.scale['xyz'.index(p[0][0])] = (int(p[1]), int(p[2]), float(p[3]))
            # (names of files beside it only: never a path out of its folder)
            if p[0] == 'obj_file':
                obj = os.path.basename(p[1])
            if p[0] == 'material':
                mat = os.path.basename(p[1])
            if p[0] == 'verts':
                on = True
            elif p[0] == 'delete_verts':
                break
            elif on and p[0].isdigit() and len(p) in (1, 9):
                rows.append([float(x) for x in p])
        self.v, self.vt, self.groups = read_obj(f'{folder}/{obj}')
        self.faces = [f for g in self.groups.values() for f in g]
        self.picture = None
        if mat:
            for line in open(f'{folder}/{mat}', encoding='utf-8'):
                p = line.split()
                if len(p) > 1 and p[0] == 'diffuseTexture':
                    self.picture = folder + '/' + os.path.basename(p[1])
        self.idx = np.zeros((len(rows), 3), int)
        self.w = np.zeros((len(rows), 3))
        self.off = np.zeros((len(rows), 3))
        for i, r in enumerate(rows):
            if len(r) == 1:
                self.idx[i], self.w[i] = int(r[0]), (1, 0, 0)
            else:
                self.idx[i], self.w[i], self.off[i] = [int(x) for x in r[:3]], r[3:6], r[6:9]
        assert len(rows) == len(self.v), (name, len(rows), len(self.v))

    def on(self, shape):
        s = np.ones(3)
        for ax, (a, b, d) in self.scale.items():
            s[ax] = abs(shape[a][ax] - shape[b][ax]) / d
        return (shape[self.idx] * self.w[:, :, None]).sum(1) + self.off * s


def triangles(faces):
    """Quads and triangles of (vertex, uv) corners as triangles."""
    out = []
    for f in faces:
        for i in range(1, len(f) - 1):
            out.append((f[0], f[i], f[i + 1]))
    return np.array(out)   # n, 3, 2


def normals(v, tri):
    n = np.zeros_like(v)
    fn = np.cross(v[tri[:, 1]] - v[tri[:, 0]], v[tri[:, 2]] - v[tri[:, 0]])
    for k in range(3):
        np.add.at(n, tri[:, k], fn)
    return n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-12)


def _names(self, suffix, prefixes):
    return [k for k in self.weights if k.endswith(suffix) and k.startswith(prefixes)]


Base.weights_names = _names
