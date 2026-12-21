"""MakeHuman (CC0) bodies in Blender: morph the base mesh with MakeHuman's macro targets, build its default
skeleton where the morphed body puts the joints, and bind the skin with MakeHuman's weights.

Run inside Blender (bpy). MH_DATA points at makehuman/data from https://github.com/makehumancommunity/makehuman
(tools/soldiers/fetch.sh puts a sparse copy in .cache/makehuman).
"""
import json, math, os
import numpy as np
import bpy, bmesh
from mathutils import Vector, Matrix

MH = os.environ.get("MH_DATA", os.path.join(os.path.dirname(__file__), ".cache", "makehuman", "makehuman", "data"))
SCALE = 0.1  # MakeHuman works in decimetres

_obj_cache = {}


def load_obj(path):
    """Vertices, texture coordinates and faces (vertex indices, uv indices, group) of an OBJ file."""
    if path in _obj_cache:
        return _obj_cache[path]
    verts, uvs, faces = [], [], []
    group = None
    with open(path) as f:
        for line in f:
            if line.startswith("v "):
                verts.append([float(x) for x in line.split()[1:4]])
            elif line.startswith("vt "):
                uvs.append([float(x) for x in line.split()[1:3]])
            elif line.startswith("g "):
                group = line.split()[1]
            elif line.startswith("f "):
                vi, ti = [], []
                for corner in line.split()[1:]:
                    parts = corner.split("/")
                    vi.append(int(parts[0]) - 1)
                    ti.append(int(parts[1]) - 1 if len(parts) > 1 and parts[1] else -1)
                faces.append((vi, ti, group))
    _obj_cache[path] = (np.array(verts, dtype=np.float64), np.array(uvs, dtype=np.float64), faces)
    return _obj_cache[path]


def load_target(path):
    idx, off = [], []
    with open(path) as f:
        for line in f:
            if not line.strip() or line[0] == "#":
                continue
            p = line.split()
            idx.append(int(p[0]))
            off.append([float(p[1]), float(p[2]), float(p[3])])
    return np.array(idx, dtype=np.int64), np.array(off, dtype=np.float64).reshape(-1, 3)


def _three(v):
    """MakeHuman's slider split for min / average / max."""
    if v < 0.5:
        return {"min": 1 - v / 0.5, "average": v / 0.5, "max": 0.0}
    return {"min": 0.0, "average": 1 - (v - 0.5) / 0.5, "max": (v - 0.5) / 0.5}


def macro_targets(gender, age_years, muscle, weight, height, race):
    """(target file, weight) pairs for MakeHuman's macro sliders. gender 0 female .. 1 male; muscle, weight,
    height 0..1 with 0.5 average; race: weights for african, asian, caucasian summing to 1."""
    a = 0.5 + max(0.0, min(65.0, age_years - 25.0)) / 65.0 * 0.5
    ages = {"young": 1 - (a - 0.5) / 0.5, "old": (a - 0.5) / 0.5}
    genders = {"female": 1 - gender, "male": gender}
    muscles = {k + "muscle": v for k, v in _three(muscle).items()}
    weights = {k + "weight": v for k, v in _three(weight).items()}
    heights = {"minheight": max(0.0, (0.5 - height) / 0.5), "maxheight": max(0.0, (height - 0.5) / 0.5)}
    md = os.path.join(MH, "targets", "macrodetails")
    out = []
    for g, gw in genders.items():
        for ag, aw in ages.items():
            for r, rw in race.items():
                w = gw * aw * rw
                if w > 1e-4:
                    out.append((os.path.join(md, f"{r}-{g}-{ag}.target"), w))
            for m, mw in muscles.items():
                for wt, ww in weights.items():
                    w = gw * aw * mw * ww
                    if w > 1e-4:
                        out.append((os.path.join(md, f"universal-{g}-{ag}-{m}-{wt}.target"), w))
                        for h, hw in heights.items():
                            if w * hw > 1e-4:
                                out.append((os.path.join(md, "height", f"{g}-{ag}-{m}-{wt}-{h}.target"), w * hw))
    return out


def morphed_vertices(gender=1.0, age=30, muscle=0.6, weight=0.5, height=0.5, race=None, extra=()):
    """The base mesh's vertices (MakeHuman space: decimetres, +y up, facing +z) with the targets applied."""
    race = race or {"african": 1 / 3, "asian": 1 / 3, "caucasian": 1 / 3}
    verts, _, _ = load_obj(os.path.join(MH, "3dobjs", "base.obj"))
    v = verts.copy()
    for path, w in list(macro_targets(gender, age, muscle, weight, height, race)) + list(extra):
        if os.path.exists(path):
            idx, off = load_target(path)
            v[idx] += off * w
    # Stand on the ground: the soles at height 0.
    _, _, faces = load_obj(os.path.join(MH, "3dobjs", "base.obj"))
    body = sorted({i for vi, _, g in faces if g == "body" for i in vi})
    v[:, 1] -= v[body, 1].min()
    return v


def to_blender(p):
    """MakeHuman (x, y up, z forward, dm) to Blender (x, -y forward, z up, m)."""
    p = np.asarray(p)
    return np.stack([p[..., 0], -p[..., 2], p[..., 1]], axis=-1) * SCALE


def make_body(name, mh_verts, groups=("body",)):
    """The body mesh from the faces in the named OBJ groups. Returns the object and the map from base-mesh
    vertex index to mesh vertex index."""
    _, uvs, faces = load_obj(os.path.join(MH, "3dobjs", "base.obj"))
    used = sorted({i for vi, _, g in faces if g in groups for i in vi})
    remap = {old: new for new, old in enumerate(used)}
    pos = to_blender(mh_verts[used])
    mesh = bpy.data.meshes.new(name)
    bm = bmesh.new()
    bverts = [bm.verts.new(Vector(p)) for p in pos]
    bm.verts.ensure_lookup_table()
    uv_layer = bm.loops.layers.uv.new("UVMap")
    for vi, ti, g in faces:
        if g not in groups:
            continue
        try:
            f = bm.faces.new([bverts[remap[i]] for i in vi])
        except ValueError:
            continue  # a face twice
        for loop, t in zip(f.loops, ti):
            if t >= 0:
                loop[uv_layer].uv = (uvs[t][0], uvs[t][1])
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    for p in mesh.polygons:
        p.use_smooth = True
    return obj, remap


def make_skeleton(name, mh_verts, keep=None):
    """MakeHuman's default skeleton, joints placed on the morphed body. keep(bone name) -> bool drops bones
    (their children move up to the nearest kept parent). Returns the armature object."""
    skel = json.load(open(os.path.join(MH, "rigs", "default.mhskel")))
    joints = {j: to_blender(mh_verts[idx].mean(axis=0)) for j, idx in skel["joints"].items()}
    bones = skel["bones"]
    arm = bpy.data.armatures.new(name)
    obj = bpy.data.objects.new(name, arm)
    bpy.context.scene.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode="EDIT")
    made = {}

    def kept_parent(b):
        p = bones[b]["parent"]
        while p is not None and keep is not None and not keep(p):
            p = bones[p]["parent"]
        return p

    order = []
    seen = set()

    def visit(b):
        if b in seen:
            return
        p = bones[b]["parent"]
        if p is not None:
            visit(p)
        seen.add(b)
        order.append(b)

    for b in bones:
        visit(b)
    for b in order:
        if keep is not None and not keep(b):
            continue
        eb = arm.edit_bones.new(b)
        eb.head = Vector(joints[bones[b]["head"]])
        eb.tail = Vector(joints[bones[b]["tail"]])
        if (eb.tail - eb.head).length < 1e-4:
            eb.tail = eb.head + Vector((0, 0, 0.01))
        plane = bones[b].get("rotation_plane")
        if plane and plane in skel["planes"]:
            p1, p2, p3 = (Vector(joints[j]) for j in skel["planes"][plane])
            n = (p2 - p1).cross(p3 - p2)
            if n.length > 1e-8:
                eb.align_roll(n.normalized())
        p = kept_parent(b)
        if p is not None:
            eb.parent = made[p]
        made[b] = eb
    bpy.ops.object.mode_set(mode="OBJECT")
    return obj


def bind(body, arm, remap, keep=None):
    """Vertex groups from MakeHuman's weights; weights of dropped bones go to their nearest kept parent."""
    skel = json.load(open(os.path.join(MH, "rigs", "default.mhskel")))
    data = json.load(open(os.path.join(MH, "rigs", "default_weights.mhw")))["weights"]
    totals = {}
    for bone, pairs in data.items():
        target = bone
        while keep is not None and target is not None and not keep(target):
            target = skel["bones"][target]["parent"]
        if target is None:
            continue
        acc = totals.setdefault(target, {})
        for vi, w in pairs:
            if vi in remap:
                acc[remap[vi]] = acc.get(remap[vi], 0.0) + w
    for bone, acc in totals.items():
        g = body.vertex_groups.get(bone) or body.vertex_groups.new(name=bone)
        for vi, w in acc.items():
            g.add([vi], w, "REPLACE")
    mod = body.modifiers.new("Armature", "ARMATURE")
    mod.object = arm
    body.parent = arm


def fit_proxy(mhclo_path, mh_verts):
    """A MakeHuman proxy (.mhclo: eyes, clothes) fitted to the morphed body. Returns (obj path, MH-space verts)."""
    lines = open(mhclo_path).read().splitlines()
    scales = {}
    obj_file = None
    fit = []
    in_verts = False
    for line in lines:
        p = line.split()
        if not p or p[0].startswith("#"):
            continue
        if p[0] == "obj_file":
            obj_file = os.path.join(os.path.dirname(mhclo_path), p[1])
        elif p[0] in ("x_scale", "y_scale", "z_scale"):
            axis = "xyz".index(p[0][0])
            a, b, d = int(p[1]), int(p[2]), float(p[3])
            scales[axis] = abs(mh_verts[a][axis] - mh_verts[b][axis]) / d
        elif p[0] == "verts":
            in_verts = True
        elif in_verts and len(p) >= 9:
            fit.append(p)
        elif in_verts and p[0] in ("weights", "delete_verts", "texture", "material"):
            in_verts = False
    out = []
    for p in fit:
        a, b, c = int(p[0]), int(p[1]), int(p[2])
        w = [float(x) for x in p[3:6]]
        o = [float(x) for x in p[6:9]]
        pos = mh_verts[a] * w[0] + mh_verts[b] * w[1] + mh_verts[c] * w[2]
        pos = pos + np.array([o[0] * scales.get(0, 1), o[1] * scales.get(1, 1), o[2] * scales.get(2, 1)])
        out.append(pos)
    return obj_file, np.array(out)


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def joints(mh_verts):
    """Every MakeHuman joint position (Blender space) for the morphed body."""
    skel = json.load(open(os.path.join(MH, "rigs", "default.mhskel")))
    return {j: Vector(to_blender(mh_verts[idx].mean(axis=0))) for j, idx in skel["joints"].items()}
