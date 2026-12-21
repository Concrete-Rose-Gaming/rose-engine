"""Firearms modelled in Blender from simple solids with bevels: an M4-style carbine, an AK-pattern rifle and a
hunting rifle. Each faces -Y (Blender's front), with the pistol grip at the origin, +Z up, metres.
Each builder returns (object, spec): spec["butt"] is how far behind the grip the butt plate is, spec["bore"] how
high the barrel's axis sits above the grip, spec["muzzle"] where the muzzle is (for flashes).
"""
import math
import bpy, bmesh
from mathutils import Vector, Matrix


def material(name, color, metallic=0.0, roughness=0.6):
    m = bpy.data.materials.get(name)
    if m:
        return m
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    return m


def srgb(r, g, b):
    f = lambda c: (c / 255) ** 2.2
    return (f(r), f(g), f(b))


class Builder:
    """Collects bevelled boxes and cylinders into one mesh, a material per part."""

    def __init__(self, name):
        self.bm = bmesh.new()
        self.name = name
        self.mats = []

    def _mat(self, m):
        if m not in self.mats:
            self.mats.append(m)
        return self.mats.index(m)

    def box(self, center, size, mat, bevel=0.002, rot=None):
        bm2 = bmesh.new()
        bmesh.ops.create_cube(bm2, size=1.0)
        bmesh.ops.scale(bm2, vec=Vector(size), verts=bm2.verts)
        if bevel > 0:
            bmesh.ops.bevel(bm2, geom=bm2.edges[:] + bm2.verts[:], offset=bevel, segments=2, affect="EDGES")
        if rot is not None:
            bmesh.ops.rotate(bm2, matrix=rot, verts=bm2.verts)
        bmesh.ops.translate(bm2, vec=Vector(center), verts=bm2.verts)
        self._merge(bm2, mat)

    def cyl(self, start, end, radius, mat, segments=16, radius2=None, smooth=True):
        start, end = Vector(start), Vector(end)
        d = end - start
        bm2 = bmesh.new()
        bmesh.ops.create_cone(bm2, cap_ends=True, segments=segments, radius1=radius, radius2=radius if radius2 is None else radius2, depth=d.length)
        rot = Vector((0, 0, 1)).rotation_difference(d.normalized()).to_matrix().to_4x4()
        bmesh.ops.transform(bm2, matrix=rot, verts=bm2.verts)
        bmesh.ops.translate(bm2, vec=(start + end) / 2, verts=bm2.verts)
        if smooth:
            for f in bm2.faces:
                f.smooth = len(f.verts) == 4
        self._merge(bm2, mat)

    def prism(self, outline, width, mat, bevel=0.002):
        """A side profile (y, z points, counter-clockwise) extruded across x."""
        bm2 = bmesh.new()
        verts = [bm2.verts.new((-width / 2, y, z)) for y, z in outline]
        f = bm2.faces.new(verts)
        r = bmesh.ops.extrude_face_region(bm2, geom=[f])
        bmesh.ops.translate(bm2, vec=(width, 0, 0), verts=[v for v in r["geom"] if isinstance(v, bmesh.types.BMVert)])
        bmesh.ops.recalc_face_normals(bm2, faces=bm2.faces)
        if bevel > 0:
            bmesh.ops.bevel(bm2, geom=bm2.edges[:], offset=bevel, segments=1, affect="EDGES", clamp_overlap=True)
        self._merge(bm2, mat)

    def _merge(self, bm2, mat):
        index = self._mat(mat)
        for f in bm2.faces:
            f.material_index = index
        mesh = bpy.data.meshes.new("tmp")
        bm2.to_mesh(mesh)
        bm2.free()
        self.bm.from_mesh(mesh)
        bpy.data.meshes.remove(mesh)

    def done(self):
        mesh = bpy.data.meshes.new(self.name)
        self.bm.to_mesh(mesh)
        self.bm.free()
        for m in self.mats:
            mesh.materials.append(m)
        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.scene.collection.objects.link(obj)
        return obj


def carbine(name="carbine"):
    """M4-style carbine, black and dark grey."""
    black = material("gun_black", srgb(28, 28, 30), metallic=0.5, roughness=0.42)
    poly = material("gun_polymer", srgb(40, 40, 38), metallic=0.0, roughness=0.62)
    steel = material("gun_steel", srgb(52, 54, 58), metallic=0.9, roughness=0.35)
    b = Builder(name)
    # Receiver (upper and lower), grip at the origin, barrel forward along -Y.
    b.box((0, -0.06, 0.055), (0.026, 0.23, 0.05), black)              # upper receiver
    b.box((0, -0.04, 0.02), (0.024, 0.16, 0.04), black)               # lower receiver
    b.box((0, -0.075, 0.087), (0.022, 0.2, 0.012), black, bevel=0.001)  # top rail
    for i in range(14):
        b.box((0, -0.0 - 0.014 * i, 0.095), (0.024, 0.006, 0.006), black, bevel=0.0)
    b.box((0, -0.115, -0.04), (0.022, 0.035, 0.11), steel, rot=Matrix.Rotation(math.radians(-12), 4, "X"))  # magazine
    b.box((0, -0.125, -0.105), (0.022, 0.032, 0.03), steel, rot=Matrix.Rotation(math.radians(-22), 4, "X"))
    b.box((0, 0.012, -0.035), (0.022, 0.03, 0.075), poly, rot=Matrix.Rotation(math.radians(20), 4, "X"))   # pistol grip
    b.box((0, -0.03, -0.012), (0.004, 0.05, 0.004), black, bevel=0.0)  # trigger guard
    b.cyl((0, -0.175, 0.055), (0, -0.37, 0.055), 0.021, poly, segments=8)  # handguard
    b.box((0, -0.27, 0.078), (0.014, 0.19, 0.008), black, bevel=0.001)
    b.cyl((0, -0.37, 0.055), (0, -0.53, 0.055), 0.0085, steel)         # barrel
    b.cyl((0, -0.53, 0.055), (0, -0.575, 0.055), 0.011, black, segments=10)  # flash hider
    b.box((0, -0.385, 0.085), (0.012, 0.015, 0.05), black)             # front sight post
    b.box((0, -0.01, 0.105), (0.03, 0.06, 0.035), black)               # optic
    b.cyl((0, 0.01, 0.12), (0, -0.04, 0.12), 0.016, black, segments=12)
    b.cyl((0, 0.06, 0.055), (0, 0.16, 0.055), 0.013, black, segments=10)  # buffer tube
    b.prism([(0.11, 0.075), (0.23, 0.07), (0.24, -0.04), (0.205, -0.045), (0.12, 0.03)], 0.034, poly)  # stock
    obj = b.done()
    return obj, {"butt": 0.24, "bore": 0.055, "sight": 0.12, "muzzle": Vector((0, -0.575, 0.055))}


def kalashnikov(name="kalashnikov"):
    """AK-pattern rifle: blued steel and wood."""
    steel = material("ak_steel", srgb(38, 38, 40), metallic=0.85, roughness=0.4)
    wood = material("ak_wood", srgb(122, 62, 30), metallic=0.0, roughness=0.55)
    b = Builder(name)
    b.box((0, -0.07, 0.045), (0.03, 0.24, 0.055), steel)                # receiver
    b.box((0, -0.07, 0.076), (0.026, 0.22, 0.012), steel, bevel=0.004)  # dust cover
    b.prism([(-0.13, 0.025), (-0.095, 0.025), (-0.1, -0.06), (-0.125, -0.14), (-0.16, -0.2), (-0.195, -0.18), (-0.165, -0.12), (-0.14, -0.05)], 0.026, steel)  # curved magazine
    b.box((0, 0.015, -0.03), (0.022, 0.03, 0.07), wood, rot=Matrix.Rotation(math.radians(22), 4, "X"))   # grip
    b.cyl((0, -0.19, 0.04), (0, -0.37, 0.04), 0.024, wood, segments=10)  # lower handguard
    b.cyl((0, -0.21, 0.08), (0, -0.33, 0.08), 0.014, wood, segments=8)   # gas tube cover
    b.cyl((0, -0.37, 0.05), (0, -0.6, 0.05), 0.009, steel)               # barrel
    b.box((0, -0.53, 0.07), (0.012, 0.02, 0.04), steel)                  # front sight block
    b.cyl((0, -0.6, 0.05), (0, -0.64, 0.05), 0.012, steel, segments=10)  # muzzle brake
    b.prism([(0.04, 0.07), (0.27, 0.02), (0.27, -0.09), (0.22, -0.085), (0.04, 0.02)], 0.038, wood)  # stock
    obj = b.done()
    return obj, {"butt": 0.27, "bore": 0.05, "sight": 0.085, "muzzle": Vector((0, -0.64, 0.05))}


def hunting_rifle(name="hunting_rifle"):
    """Bolt-action deer rifle with a scope: what militias and mountain men carry."""
    steel = material("hr_steel", srgb(30, 30, 33), metallic=0.85, roughness=0.32)
    wood = material("hr_wood", srgb(96, 52, 28), metallic=0.0, roughness=0.45)
    b = Builder(name)
    b.prism([(0.30, 0.06), (0.30, -0.075), (0.24, -0.07), (0.08, -0.03), (0.02, -0.05), (-0.01, -0.045), (-0.03, 0.035), (-0.38, 0.045), (-0.38, 0.07), (0.05, 0.07), (0.12, 0.055)], 0.04, wood, bevel=0.004)
    b.box((0, -0.08, 0.075), (0.026, 0.2, 0.03), steel)
    b.cyl((0, -0.18, 0.075), (0, -0.66, 0.075), 0.009, steel)
    b.cyl((0, 0.02, 0.12), (0, -0.24, 0.12), 0.013, steel, segments=12)   # scope
    b.cyl((0, 0.05, 0.12), (0, 0.02, 0.12), 0.018, steel, segments=12, radius2=0.013)
    b.cyl((0, -0.24, 0.12), (0, -0.28, 0.12), 0.013, steel, segments=12, radius2=0.02)
    b.cyl((0.02, -0.02, 0.075), (0.05, -0.02, 0.06), 0.005, steel, segments=6)  # bolt handle
    obj = b.done()
    return obj, {"butt": 0.30, "bore": 0.075, "sight": 0.12, "muzzle": Vector((0, -0.66, 0.075))}
