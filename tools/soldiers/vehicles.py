"""Vehicles for Project 4X-2, modelled in Blender from bevelled solids with worn-paint textures.

Each faces -Y (Blender's front; +Z forward in the game), wheels or tracks on z = 0, metres. Moving parts are separate
objects (glTF nodes the game turns): "turret", "gun", "rotor", "tail_rotor", "prop", and empty "muzzle" points.
Faction markings are 'paint' (vertex alpha 0.5): the game colours them; the rest keeps its own paint.

    python3 tools/soldiers/vehicles.py OUT_DIR [name ...]
"""
import math, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
import bpy, bmesh
from mathutils import Matrix, Vector
import outfit

TEX = 512


def worn_paint(name, color, seed=1, rust=0.25, roughness=0.62, metallic=0.25):
    """Painted steel that has seen ten years since the war: faded, dusty, chipped to rust in places."""
    rng_scale = 6
    base = np.ones((TEX, TEX, 3)) * np.array(color)
    dust = outfit._noise(TEX, rng_scale, seed, octaves=5)
    chips = outfit._noise(TEX, 28, seed + 3, octaves=3)
    streak = outfit._noise(TEX, 3, seed + 5, octaves=2)
    img = base * (0.82 + 0.3 * dust[..., None])
    img = img * 0.85 + np.array([0.62, 0.55, 0.45]) * 0.15 * dust[..., None]  # dust settles everywhere
    rusty = (chips > 1 - rust * 0.35)[..., None]
    img = np.where(rusty, np.array([0.36, 0.2, 0.12]) * (0.8 + 0.4 * chips[..., None]), img)
    y = np.arange(TEX)[:, None] / TEX
    img = img * (1 - 0.12 * streak[..., None] * y[..., None])  # grime runs down
    height = 0.6 * dust + 0.6 * rusty[..., 0] * chips
    return outfit.textured_material(name, np.clip(img, 0, 1), height, roughness=roughness, metallic=metallic, normal_strength=0.5)


class Parts:
    """Bevelled boxes, wedges and cylinders gathered into one object, a material per part, with UVs."""

    def __init__(self, name):
        self.name, self.bm, self.mats = name, bmesh.new(), []
        self.bm.loops.layers.uv.new("UVMap")

    def _add(self, bm2, mat):
        if mat not in self.mats:
            self.mats.append(mat)
        i = self.mats.index(mat)
        for f in bm2.faces:
            f.material_index = i
        mesh = bpy.data.meshes.new("tmp")
        bm2.to_mesh(mesh)
        bm2.free()
        self.bm.from_mesh(mesh)
        bpy.data.meshes.remove(mesh)

    @staticmethod
    def _new():
        b = bmesh.new()
        b.loops.layers.uv.new("UVMap")
        return b

    def box(self, center, size, mat, bevel=0.02, rot=None):
        b = self._new()
        bmesh.ops.create_cube(b, size=1.0, calc_uvs=True)
        bmesh.ops.scale(b, vec=Vector(size), verts=b.verts)
        if bevel:
            bmesh.ops.bevel(b, geom=b.edges[:] + b.verts[:], offset=bevel, segments=2, affect="EDGES", clamp_overlap=True)
        if rot is not None:
            bmesh.ops.rotate(b, matrix=rot, verts=b.verts)
        bmesh.ops.translate(b, vec=Vector(center), verts=b.verts)
        self._add(b, mat)

    def cyl(self, start, end, radius, mat, segments=16, radius2=None, caps=True):
        start, end = Vector(start), Vector(end)
        d = end - start
        b = self._new()
        bmesh.ops.create_cone(b, cap_ends=caps, segments=segments, radius1=radius, radius2=radius if radius2 is None else radius2, depth=d.length, calc_uvs=True)
        bmesh.ops.transform(b, matrix=Vector((0, 0, 1)).rotation_difference(d.normalized()).to_matrix().to_4x4(), verts=b.verts)
        bmesh.ops.translate(b, vec=(start + end) / 2, verts=b.verts)
        for f in b.faces:
            f.smooth = len(f.verts) == 4
        self._add(b, mat)

    def side(self, outline, width, mat, x=0.0, bevel=0.015):
        """A side profile (y, z points round the shape) extruded across x, centred on x."""
        b = self._new()
        verts = [b.verts.new((x - width / 2, y, z)) for y, z in outline]
        f = b.faces.new(verts)
        r = bmesh.ops.extrude_face_region(b, geom=[f])
        bmesh.ops.translate(b, vec=(width, 0, 0), verts=[v for v in r["geom"] if isinstance(v, bmesh.types.BMVert)])
        bmesh.ops.recalc_face_normals(b, faces=b.faces)
        if bevel:
            bmesh.ops.bevel(b, geom=b.edges[:], offset=bevel, segments=1, affect="EDGES", clamp_overlap=True)
        # Box-project UVs so the paint texture lies on every face.
        uv = b.loops.layers.uv.active
        for face in b.faces:
            n = face.normal
            axis = max(range(3), key=lambda k: abs(n[k]))
            for loop in face.loops:
                c = loop.vert.co
                u, v = [(c.y, c.z), (c.x, c.z), (c.x, c.y)][axis]
                loop[uv].uv = (u * 0.5, v * 0.5)
        self._add(b, mat)

    def done(self, parent=None, at=(0, 0, 0)):
        mesh = bpy.data.meshes.new(self.name)
        self.bm.to_mesh(mesh)
        self.bm.free()
        for m in self.mats:
            mesh.materials.append(m)
        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.scene.collection.objects.link(obj)
        obj.location = at
        if parent is not None:
            obj.parent = parent
            obj.location = Vector(at) - parent.matrix_world.translation
        alphas = {}
        for i, m in enumerate(self.mats):
            alphas[i] = 0.5 if m.name.startswith("paint") else 1.0
        # Vertex alpha per material: paint for faction markings.
        col = mesh.color_attributes.new("Col", "FLOAT_COLOR", "POINT")
        a = np.ones(len(mesh.vertices))
        for p in mesh.polygons:
            for v in p.vertices:
                a[v] = min(a[v], alphas[p.material_index])
        col.data.foreach_set("color", np.stack([np.ones_like(a)] * 3 + [a], -1).astype(np.float32).ravel())
        mesh.color_attributes.active_color = col
        for m in self.mats:
            outfit._use_vertex_color(m)
        return obj


def empty(name, parent, at):
    e = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(e)
    e.parent = parent
    e.location = Vector(at) - (parent.matrix_world.translation if parent else Vector())
    return e


def wheel(p, at, radius, width, tyre, hub, spokes=True):
    x, y, z = at
    p.cyl((x - width / 2, y, z), (x + width / 2, y, z), radius, tyre, segments=20)
    p.cyl((x - width / 2 - 0.005 * (1 if x < 0 else -1), y, z), (x + width / 2 + 0.005, y, z), radius * 0.55, hub, segments=12)


# ------------------------------------------------------------------------------------------------ the vehicles

def tank():
    """A main battle tank in the Abrams mould: angular turret, long gun, skirted tracks."""
    paint = worn_paint("tank_paint", (0.55, 0.49, 0.36), seed=11, rust=0.15)
    dark = outfit.plain_material("tank_dark", (0.12, 0.12, 0.11), roughness=0.8)
    track = outfit.plain_material("track", (0.16, 0.15, 0.14), roughness=0.9, metallic=0.4)
    mark = outfit.plain_material("paint_mark", (1, 1, 1), roughness=0.6)
    hull = Parts("hull")
    L, W = 7.9, 3.66
    # Hull: sloped glacis at the front, deck, sloped back.
    hull.side([(-3.95, 0.95), (-3.2, 1.55), (3.7, 1.6), (3.95, 1.25), (3.8, 0.55), (-3.4, 0.45)], 2.3, paint)
    for s in (-1, 1):
        hull.side([(-3.9, 1.0), (-3.6, 1.5), (3.75, 1.5), (3.9, 0.9), (3.8, 0.75), (-3.7, 0.75)], 0.08, paint, x=s * 1.78)  # skirts
        for i in range(7):
            wheel(hull, (s * 1.45, -2.9 + i * 0.97, 0.38), 0.37, 0.5, track, dark)
        hull.cyl((s * 1.45, -3.55, 0.75), (s * 1.45 + 0.01, -3.55, 0.75), 0.33, dark)
        # Track: a loop of plates round the wheels.
        hull.box((s * 1.45, 0, 0.04), (0.62, 7.0, 0.08), track, bevel=0.02)
        hull.box((s * 1.45, 0.1, 0.83), (0.62, 6.9, 0.08), track, bevel=0.02)
        hull.side([(-3.65, 0.8), (-3.85, 0.5), (-3.55, 0.05), (-3.3, 0.05), (-3.55, 0.5), (-3.4, 0.8)], 0.6, track, x=s * 1.45)
        hull.box((s * 0.6, 3.75, 1.25), (0.5, 0.25, 0.35), dark, bevel=0.03)  # exhaust grilles
    hull.box((0, -3.6, 1.0), (1.6, 0.1, 0.25), mark, bevel=0.01)              # faction band on the bow
    hull.box((0, 3.3, 1.63), (2.0, 0.9, 0.06), dark, bevel=0.01)                # engine deck grille
    body = hull.done()
    tur = Parts("turret")
    tur.side([(-1.9, 0.0), (-1.4, 0.75), (2.4, 0.75), (2.7, 0.55), (2.6, 0.0)], 3.3, paint, bevel=0.04)
    for s in (-1, 1):
        tur.side([(-1.95, 0.05), (-1.6, 0.7), (-0.4, 0.72), (-0.4, 0.05)], 0.25, paint, x=s * 1.65, bevel=0.03)  # cheek armour
        tur.box((s * 1.5, 1.9, 0.45), (0.35, 0.9, 0.5), dark, bevel=0.03)        # stowage
    tur.box((0.55, 0.3, 0.9), (0.6, 0.7, 0.3), paint, bevel=0.04)                # commander's cupola
    tur.cyl((0.55, 0.3, 1.05), (0.55, 0.3, 1.25), 0.06, dark)
    tur.cyl((0.55, 0.0, 1.15), (0.55, -0.9, 1.15), 0.035, dark, segments=8)       # .50 cal
    tur.box((-0.6, -0.9, 0.85), (0.35, 0.4, 0.25), dark, bevel=0.03)             # gunner's sight
    tur.box((0, 2.3, 0.4), (2.4, 0.06, 0.35), mark, bevel=0.01)                  # faction band round the back
    turret = tur.done(body, (0, 0.2, 1.6))
    g = Parts("gun")
    g.box((0, -0.35, 0), (0.8, 0.7, 0.6), paint, bevel=0.05)                     # mantlet
    g.cyl((0, -0.6, 0), (0, -5.4, 0), 0.085, dark, segments=12)
    g.cyl((0, -2.6, 0), (0, -3.3, 0), 0.14, dark, segments=12)                    # bore evacuator
    gun = g.done(turret, (0, -1.6, 2.0))
    empty("muzzle", gun, (0, -7.0, 2.0))
    return body


def technical():
    """A pickup with a machine gun in the bed: the militias' cavalry."""
    paint = worn_paint("truck_paint", (0.62, 0.62, 0.6), seed=21, rust=0.6, metallic=0.4)
    dark = outfit.plain_material("truck_dark", (0.08, 0.08, 0.08), roughness=0.5)
    glass = outfit.plain_material("glass", (0.18, 0.22, 0.25), roughness=0.08, metallic=0.2)
    tyre = outfit.plain_material("tyre", (0.07, 0.07, 0.07), roughness=0.9)
    steel = outfit.plain_material("steel", (0.32, 0.32, 0.33), roughness=0.4, metallic=0.9)
    mark = outfit.plain_material("paint_mark", (1, 1, 1), roughness=0.6)
    b = Parts("hull")
    b.side([(-2.7, 0.55), (-2.75, 0.95), (-1.5, 1.05), (-0.9, 1.75), (0.35, 1.8), (0.45, 1.05), (2.7, 1.05), (2.75, 0.55)], 1.9, paint, bevel=0.05)
    b.box((0, 1.55, 1.05), (1.8, 2.3, 0.05), dark, bevel=0.0)                     # bed floor
    for s in (-1, 1):
        b.side([(-1.3, 1.08), (-0.85, 1.7), (0.3, 1.72), (0.32, 1.08)], 0.02, glass, x=s * 0.96, bevel=0.0)  # side windows
        for y in (-1.75, 1.75):
            wheel(b, (s * 0.85, y, 0.4), 0.4, 0.3, tyre, steel)
        b.box((s * 0.85, -1.75, 0.82), (0.38, 0.95, 0.12), paint, bevel=0.03)   # arches
        b.box((s * 0.85, 1.75, 0.82), (0.38, 0.95, 0.12), paint, bevel=0.03)
    b.side([(-0.86, 1.12), (-0.86, 1.7), (-0.8, 1.72), (-1.42, 1.1)], 1.7, glass, bevel=0.0)  # windscreen
    b.box((0, -2.78, 0.7), (1.8, 0.08, 0.22), steel, bevel=0.02)                    # bumper
    b.box((0, -2.78, 0.9), (1.2, 0.06, 0.2), dark, bevel=0.01)                      # grille
    b.box((0, 0.6, 1.88), (1.5, 0.06, 0.12), mark, bevel=0.0)                        # faction stripe on the cab roof
    body = b.done()
    m = Parts("turret")
    m.cyl((0, 0, 0), (0, 0, 0.7), 0.05, steel)                                       # pintle
    m.box((0, -0.25, 0.75), (0.16, 0.6, 0.14), dark, bevel=0.01)
    m.cyl((0, -0.55, 0.78), (0, -1.15, 0.78), 0.025, dark, segments=8)
    m.box((0, -0.3, 0.98), (0.7, 0.05, 0.38), steel, bevel=0.01)                     # gun shield
    gun = m.done(body, (0, 1.4, 1.1))
    empty("muzzle", gun, (0, 1.4 - 1.15, 1.1 + 0.78))
    return body


def armored_car():
    """A Humvee-style armoured car with a ring-mounted machine gun."""
    paint = worn_paint("hmmwv_paint", (0.30, 0.32, 0.24), seed=31, rust=0.2)
    dark = outfit.plain_material("car_dark", (0.07, 0.07, 0.07), roughness=0.6)
    glass = outfit.plain_material("glass", (0.18, 0.22, 0.25), roughness=0.08, metallic=0.2)
    tyre = outfit.plain_material("tyre", (0.07, 0.07, 0.07), roughness=0.9)
    mark = outfit.plain_material("paint_mark", (1, 1, 1), roughness=0.6)
    b = Parts("hull")
    b.side([(-2.45, 0.6), (-2.45, 1.05), (-1.1, 1.22), (-0.95, 1.85), (2.3, 1.85), (2.45, 1.55), (2.45, 0.6)], 2.15, paint, bevel=0.06)
    for s in (-1, 1):
        for y in (-1.6, 1.6):
            wheel(b, (s * 0.92, y, 0.47), 0.47, 0.38, tyre, dark)
        b.side([(-0.9, 1.3), (-0.8, 1.75), (0.3, 1.75), (0.3, 1.3)], 0.02, glass, x=s * 1.08, bevel=0.0)
        b.box((s * 1.08, 0.9, 1.2), (0.04, 1.0, 0.7), paint, bevel=0.01)             # doors
    b.side([(-1.05, 1.28), (-0.92, 1.78), (-0.88, 1.78), (-1.0, 1.28)], 1.9, glass, bevel=0.0)
    b.box((0, -2.48, 0.95), (1.3, 0.05, 0.3), dark, bevel=0.01)
    b.box((0, 0.6, 1.88), (1.2, 0.8, 0.05), mark, bevel=0.0)                        # roof marking
    body = b.done()
    t = Parts("turret")
    t.cyl((0, 0, 0), (0, 0, 0.35), 0.55, paint, segments=20)
    t.box((0, -0.5, 0.55), (0.9, 0.08, 0.5), paint, bevel=0.02)                     # gun shield
    t.box((0, -0.35, 0.55), (0.14, 0.6, 0.14), dark, bevel=0.01)
    t.cyl((0, -0.6, 0.58), (0, -1.3, 0.58), 0.03, dark, segments=8)
    gun = t.done(body, (0, 0.5, 1.86))
    empty("muzzle", gun, (0, 0.5 - 1.3, 1.86 + 0.58))
    return body


def gunship():
    """An Apache-style attack helicopter: tandem cockpit, stub wings with rocket pods, chin gun."""
    paint = worn_paint("heli_paint", (0.22, 0.25, 0.2), seed=41, rust=0.08, roughness=0.55)
    dark = outfit.plain_material("heli_dark", (0.06, 0.06, 0.06), roughness=0.5)
    glass = outfit.plain_material("canopy", (0.15, 0.2, 0.24), roughness=0.05, metallic=0.3)
    mark = outfit.plain_material("paint_mark", (1, 1, 1), roughness=0.6)
    b = Parts("hull")
    b.side([(-4.4, 1.2), (-4.0, 1.7), (-1.2, 2.4), (1.2, 2.5), (2.4, 2.1), (8.0, 2.0), (8.3, 2.2), (8.3, 1.8), (2.2, 1.35), (0.6, 0.9), (-3.4, 0.85)], 1.1, paint, bevel=0.06)
    b.side([(-4.0, 1.75), (-3.2, 2.25), (-1.0, 2.55), (-0.6, 2.4), (-2.6, 1.8)], 0.9, glass, bevel=0.03)
    b.side([(7.4, 2.1), (8.2, 3.3), (8.6, 3.3), (8.2, 2.0)], 0.12, paint, bevel=0.02)  # tail fin
    b.box((0, 7.9, 1.95), (3.0, 0.5, 0.06), paint, bevel=0.01)                       # stabiliser
    for s in (-1, 1):
        b.box((s * 1.4, -0.4, 1.5), (1.9, 0.9, 0.1), paint, bevel=0.02)              # stub wing
        b.cyl((s * 2.0, -1.4, 1.3), (s * 2.0, 0.5, 1.3), 0.22, dark, segments=12)    # rocket pod
        b.cyl((s * 0.85, -0.4, 2.45), (s * 0.85, 1.8, 2.45), 0.32, paint, segments=14)  # engine nacelles
        b.box((s * 0.4, 0.3, 0.45), (0.06, 2.4, 0.06), dark, bevel=0.0)              # gear
        b.cyl((s * 0.4, -1.2, 0.15), (s * 0.4, -1.2, 0.5), 0.05, dark, segments=8)
    b.box((0, 4.0, 2.05), (0.04, 2.5, 0.3), mark, bevel=0.0)
    b.box((0, -3.4, 0.75), (0.45, 0.45, 0.35), dark, bevel=0.05)                     # chin gun
    b.cyl((0, -3.6, 0.65), (0, -4.6, 0.65), 0.03, dark, segments=8)
    body = b.done()
    r = Parts("rotor")
    r.cyl((0, 0, 0), (0, 0, 0.4), 0.18, dark)
    for k in range(4):
        rot = Matrix.Rotation(k * math.pi / 2, 3, "Z")
        r.box(rot @ Vector((3.0, 0, 0.35)), (5.8, 0.5, 0.05), dark, bevel=0.01, rot=rot.to_4x4())
    rotor = r.done(body, (0, 0.2, 2.85))
    t = Parts("tail_rotor")
    for k in range(4):
        rot = Matrix.Rotation(k * math.pi / 2 + 0.3, 3, "X")
        t.box(rot @ Vector((0, 0, 0.65)), (0.05, 0.22, 1.3), dark, bevel=0.0, rot=rot.to_4x4())
    t.done(body, (-0.25, 8.3, 2.8))
    empty("muzzle", body, (0, -4.6, 0.65))
    return body


def chopper():
    """A Huey: the workhorse helicopter, door gunners and all."""
    paint = worn_paint("huey_paint", (0.30, 0.31, 0.24), seed=51, rust=0.12, roughness=0.6)
    dark = outfit.plain_material("heli_dark", (0.06, 0.06, 0.06), roughness=0.5)
    glass = outfit.plain_material("canopy", (0.15, 0.2, 0.24), roughness=0.05, metallic=0.3)
    mark = outfit.plain_material("paint_mark", (1, 1, 1), roughness=0.6)
    b = Parts("hull")
    b.side([(-3.0, 1.0), (-2.9, 1.9), (-1.8, 2.75), (1.6, 2.8), (2.5, 2.4), (8.4, 2.1), (8.5, 2.35), (8.5, 1.85), (2.4, 1.5), (1.6, 0.55), (-2.2, 0.55)], 2.4, paint, bevel=0.08)
    b.side([(-2.95, 1.25), (-2.8, 2.0), (-1.75, 2.72), (-1.2, 2.7), (-1.3, 1.2)], 2.3, glass, bevel=0.04)
    b.side([(7.8, 2.2), (8.5, 3.6), (8.9, 3.6), (8.6, 2.0)], 0.14, paint, bevel=0.02)
    for s in (-1, 1):
        b.box((s * 1.25, -0.1, 0.06), (0.1, 4.2, 0.1), dark, bevel=0.03)              # skids
        b.box((s * 1.0, -1.0, 0.3), (0.5, 0.08, 0.5), dark, bevel=0.0, rot=Matrix.Rotation(s * 0.5, 4, "Y"))
        b.box((s * 1.0, 0.9, 0.3), (0.5, 0.08, 0.5), dark, bevel=0.0, rot=Matrix.Rotation(s * 0.5, 4, "Y"))
        b.box((s * 1.21, 0.2, 1.7), (0.02, 1.6, 1.0), dark, bevel=0.0)               # open doors
        b.box((s * 1.21, -0.3, 2.35), (0.02, 0.9, 0.25), mark, bevel=0.0)
    b.box((0, 0.6, 2.95), (1.0, 1.8, 0.4), paint, bevel=0.1)                          # engine housing
    body = b.done()
    r = Parts("rotor")
    r.cyl((0, 0, 0), (0, 0, 0.5), 0.15, dark)
    r.box((0, 0, 0.45), (14.6, 0.55, 0.06), dark, bevel=0.01)
    r.box((0, 0, 0.55), (0.6, 0.12, 0.12), dark, bevel=0.0)                            # stabiliser bar
    r.done(body, (0, 0.2, 3.15))
    t = Parts("tail_rotor")
    t.box((0, 0, 0), (0.05, 0.22, 2.6), dark, bevel=0.0)
    t.done(body, (-0.25, 8.55, 2.4))
    empty("muzzle", body, (1.3, 0.2, 1.6))
    return body


def crop_duster():
    """An Air Tractor-style ag plane: big radial engine, low wing, spray booms."""
    paint = worn_paint("duster_paint", (0.86, 0.72, 0.18), seed=61, rust=0.3, roughness=0.5)
    white = worn_paint("duster_white", (0.85, 0.85, 0.82), seed=62, rust=0.2, roughness=0.5)
    dark = outfit.plain_material("plane_dark", (0.06, 0.06, 0.06), roughness=0.5)
    glass = outfit.plain_material("canopy", (0.15, 0.2, 0.24), roughness=0.05, metallic=0.3)
    mark = outfit.plain_material("paint_mark", (1, 1, 1), roughness=0.6)
    b = Parts("hull")
    b.side([(-4.2, 1.6), (-4.0, 2.4), (-1.2, 2.55), (-0.6, 3.25), (0.8, 3.25), (1.2, 2.6), (5.9, 2.4), (6.3, 2.5), (6.2, 2.1), (1.2, 1.6), (-1.6, 1.35)], 1.2, paint, bevel=0.06)
    b.side([(-1.15, 2.6), (-0.6, 3.2), (0.75, 3.2), (1.0, 2.6)], 1.15, glass, bevel=0.03)
    b.cyl((0, -4.2, 2.0), (0, -4.6, 2.0), 0.72, dark, segments=24)                     # engine cowl
    b.box((0, -0.6, 1.75), (15.0, 2.0, 0.18), white, bevel=0.04)                         # wing
    b.box((0, 5.8, 2.45), (4.6, 1.1, 0.1), white, bevel=0.03)                            # tailplane
    b.side([(5.3, 2.4), (6.2, 4.1), (6.6, 4.1), (6.4, 2.3)], 0.12, paint, bevel=0.02)
    b.box((0, -0.1, 1.55), (13.0, 0.06, 0.06), dark, bevel=0.0)                          # spray boom
    for s in (-1, 1):
        b.box((s * 6.6, -0.6, 1.86), (1.0, 2.0, 0.06), mark, bevel=0.0)                  # wingtip markings
        b.cyl((s * 1.3, -1.2, 0.45), (s * 0.9, -1.5, 1.4), 0.06, dark, segments=8)       # gear legs
        wheel(b, (s * 1.35, -1.2, 0.42), 0.42, 0.22, dark, dark)
    body = b.done()
    p = Parts("prop")
    p.cyl((0, 0, 0), (0, -0.3, 0), 0.15, dark)
    for k in range(3):
        rot = Matrix.Rotation(k * 2 * math.pi / 3, 3, "Y")
        p.box(rot @ Vector((0, -0.25, 0.75)), (0.18, 0.04, 1.5), dark, bevel=0.01, rot=rot.to_4x4())
    p.done(body, (0, -4.65, 2.0))
    empty("muzzle", body, (0, -0.1, 1.5))
    return body


VEHICLES = {"tank": tank, "technical": technical, "armored_car": armored_car, "gunship": gunship, "chopper": chopper, "crop_duster": crop_duster}


if __name__ == "__main__":
    out = sys.argv[1]
    only = set(sys.argv[2:])
    os.makedirs(out, exist_ok=True)
    for name, make in VEHICLES.items():
        if only and name not in only:
            continue
        bpy.ops.wm.read_factory_settings(use_empty=True)
        make()
        tris = 0
        for o in bpy.data.objects:
            if o.type == "MESH":
                o.data.calc_loop_triangles()
                tris += len(o.data.loop_triangles)
        bpy.ops.export_scene.gltf(filepath=os.path.join(out, f"vehicle_{name}.glb"), export_format="GLB", export_image_format="JPEG",
                                  export_jpeg_quality=88, export_vertex_color="ACTIVE", export_animations=False)
        print(f"{name}: {tris} triangles", flush=True)
