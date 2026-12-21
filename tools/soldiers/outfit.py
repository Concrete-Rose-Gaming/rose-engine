"""Uniforms, gear and faces for MakeHuman soldiers.

Clothes are grown out of the body itself: the faces under a garment are copied, pushed out along their normals and
smoothed (so they lose the anatomy and hang like cloth), and the skin beneath is removed. Because the copies keep the
body's vertex groups they bend with it exactly. Gear (vests, helmets, caps, packs) is modelled and given the weights of
the nearest body vertex. Textures are painted with numpy in the body's own UV layout.

Vertex alpha tells the engine what each instance recolours: 0 = skin (the soldier's skin tone), 0.5 = paint (the
faction's colour), 1 = as modelled.
"""
import math, os, random
import numpy as np
import bpy, bmesh
from mathutils import Vector, Matrix, kdtree

TEX = 512


# ---------------------------------------------------------------------------------------------- textures

def _noise(size, scale, seed, octaves=4):
    """Smooth value noise in 0..1 (bilinear octaves), tileable enough for cloth."""
    rng = np.random.default_rng(seed)
    out = np.zeros((size, size))
    amp, total = 1.0, 0.0
    for o in range(octaves):
        cells = max(2, int(scale * 2 ** o))
        grid = rng.random((cells + 1, cells + 1))
        xs = np.linspace(0, cells, size, endpoint=False)
        i = xs.astype(int)
        f = xs - i
        f = f * f * (3 - 2 * f)
        a = grid[np.ix_(i, i)]
        b = grid[np.ix_(i, i + 1)]
        c = grid[np.ix_(i + 1, i)]
        d = grid[np.ix_(i + 1, i + 1)]
        fx, fy = f[None, :], f[:, None]
        out += amp * ((a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy)
        total += amp
        amp *= 0.5
    return out / total


def _srgb_to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def fabric(colors, pattern="plain", seed=1, weave=1.0):
    """Albedo (sRGB, HxWx3 0..1) and a height map for cloth: a solid colour or a camouflage of several."""
    base = np.array(colors[0], dtype=float)
    img = np.ones((TEX, TEX, 3)) * base
    if pattern == "camo":           # woodland blotches
        layers = colors[1:]
        for k, col in enumerate(layers):
            n = _noise(TEX, 22 + 6 * k, seed + k * 17, octaves=3)
            mask = n > 0.56 + 0.02 * k
            img[mask] = col
    elif pattern == "multicam":     # soft blended blotches
        for k, col in enumerate(colors[1:]):
            n = _noise(TEX, 26 + 8 * k, seed + k * 31, octaves=3)
            w = np.clip((n - 0.52) * 9, 0, 1)[..., None]
            img = img * (1 - w) + np.array(col) * w
    elif pattern == "denim":
        n = _noise(TEX, 40, seed, octaves=2)
        img = img * (0.85 + 0.3 * n[..., None])
    elif pattern == "plaid":
        y, x = np.mgrid[0:TEX, 0:TEX] / TEX
        a = (np.sin(x * 2 * math.pi * 24) > 0.3) | (np.sin(y * 2 * math.pi * 24) > 0.3)
        img[a] = np.array(colors[1])
    # Wear: faded, dirty patches.
    dirt = _noise(TEX, 3, seed + 99, octaves=5)
    img = img * (0.86 + 0.22 * dirt[..., None])
    y, x = np.mgrid[0:TEX, 0:TEX]
    threads = 0.5 + 0.5 * np.sin(x * 2 * math.pi / 3.0) * np.sin(y * 2 * math.pi / 3.0)
    img = img * (0.95 + 0.07 * threads[..., None] * weave)
    height = 0.5 * _noise(TEX, 18, seed + 7, octaves=3) + 0.12 * threads * weave
    return np.clip(img, 0, 1), height


def normal_map(height, strength=4.0):
    gx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) * strength
    gy = (np.roll(height, -1, 0) - np.roll(height, 1, 0)) * strength
    n = np.stack([-gx, gy, np.ones_like(gx)], -1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return n * 0.5 + 0.5


def image(name, rgb, data=False):
    """A Blender image from an HxWx3 array (sRGB colour unless data)."""
    img = bpy.data.images.new(name, TEX, TEX, alpha=False)
    if data:
        img.colorspace_settings.name = "Non-Color"
    px = np.concatenate([rgb[::-1], np.ones((TEX, TEX, 1))], -1).astype(np.float32)
    img.pixels.foreach_set(px.ravel())
    img.pack()
    img.file_format = "PNG" if data else "JPEG"
    return img


def textured_material(name, albedo, height=None, roughness=0.8, metallic=0.0, normal_strength=1.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = image(name + "_albedo", albedo)
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    if height is not None:
        nm = nt.nodes.new("ShaderNodeTexImage")
        nm.image = image(name + "_normal", normal_map(height), data=True)
        node = nt.nodes.new("ShaderNodeNormalMap")
        node.inputs["Strength"].default_value = normal_strength
        nt.links.new(nm.outputs["Color"], node.inputs["Color"])
        nt.links.new(node.outputs["Normal"], bsdf.inputs["Normal"])
    return m


def plain_material(name, color, roughness=0.7, metallic=0.0):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*_srgb_to_linear(np.array(color)), 1)
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    return m


# ---------------------------------------------------------------------------------------------- regions

REGION = {
    "spine": "torso", "clavicle": "torso", "shoulder01": "torso", "root": "hips",
    "upperarm": "arm", "lowerarm": "arm", "wrist": "hand", "finger": "hand",
    "pelvis": "legs", "upperleg": "legs", "lowerleg": "legs", "foot": "feet",
    "neck": "neck", "head": "head",
}


def region_of_group(name):
    base = name.split(".")[0]
    for k, v in REGION.items():
        if base.startswith(k):
            return v
    return None


def vertex_regions(obj):
    """Each vertex's region (the one whose bones weigh most on it) and its summed weights per region."""
    names = {g.index: region_of_group(g.name) for g in obj.vertex_groups}
    out, sums = [], []
    for v in obj.data.vertices:
        acc = {}
        for g in v.groups:
            r = names.get(g.group)
            if r:
                acc[r] = acc.get(r, 0.0) + g.weight
        sums.append(acc)
        out.append(max(acc, key=acc.get) if acc else None)
    return out, sums


# ---------------------------------------------------------------------------------------------- garments

def copy_faces(body, name, keep_face):
    """A new object from the body's faces where keep_face(polygon) is true (vertex groups and armature kept)."""
    obj = body.copy()
    obj.data = body.data.copy()
    obj.name = name
    obj.data.name = name
    bpy.context.scene.collection.objects.link(obj)
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.faces.ensure_lookup_table()
    gone = [f for f in bm.faces if not keep_face(f.index)]
    bmesh.ops.delete(bm, geom=gone, context="FACES")
    loose = [v for v in bm.verts if not v.link_faces]
    bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bm.to_mesh(obj.data)
    bm.free()
    return obj


def inflate(obj, thickness, smooth=6, lam=0.6):
    """Push a garment out from the skin and smooth away the anatomy. thickness(co) -> metres."""
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.normal_update()
    for v in bm.verts:
        t = thickness(v.co) if callable(thickness) else thickness
        v.co += v.normal * t
    for _ in range(smooth):
        bmesh.ops.smooth_laplacian_vert(bm, verts=[v for v in bm.verts if not v.is_boundary], lambda_factor=lam,
                                        lambda_border=0.0, use_x=True, use_y=True, use_z=True, preserve_volume=True)
    bm.to_mesh(obj.data)
    bm.free()


def set_alpha(obj, rgba_of_vertex):
    """Vertex colours (linear RGB + mask alpha) as the colour attribute the exporter writes as COLOR_0."""
    mesh = obj.data
    attr = mesh.color_attributes.get("Col") or mesh.color_attributes.new("Col", "FLOAT_COLOR", "POINT")
    data = np.array([rgba_of_vertex(v) for v in mesh.vertices], dtype=np.float32)
    attr.data.foreach_set("color", data.ravel())
    mesh.color_attributes.active_color = attr
    for m in mesh.materials:
        _use_vertex_color(m)


def _use_vertex_color(m):
    """Make the material multiply by the vertex colour, so the glTF exporter writes COLOR_0."""
    if m is None or not m.use_nodes or m.get("vc"):
        return
    nt = m.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    vc = nt.nodes.new("ShaderNodeVertexColor")
    vc.layer_name = "Col"
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    mix.blend_type = "MULTIPLY"
    mix.inputs["Factor"].default_value = 1.0
    link = next((l for l in nt.links if l.to_socket == bsdf.inputs["Base Color"]), None)
    if link:
        nt.links.new(link.from_socket, mix.inputs["A"])
        nt.links.remove(link)
    else:
        mix.inputs["A"].default_value = bsdf.inputs["Base Color"].default_value
    nt.links.new(vc.outputs["Color"], mix.inputs["B"])
    nt.links.new(mix.outputs["Result"], bsdf.inputs["Base Color"])
    m["vc"] = 1


# ---------------------------------------------------------------------------------------------- gear

def transfer_weights(target, body):
    """Give every vertex of `target` the vertex groups of the nearest body vertex (rigid gear rides the body)."""
    kd = kdtree.KDTree(len(body.data.vertices))
    for v in body.data.vertices:
        kd.insert(v.co, v.index)
    kd.balance()
    groups = {g.index: g.name for g in body.vertex_groups}
    for v in target.data.vertices:
        co, idx, _ = kd.find(v.co)
        for g in body.data.vertices[idx].groups:
            name = groups[g.group]
            tg = target.vertex_groups.get(name) or target.vertex_groups.new(name=name)
            tg.add([v.index], g.weight, "REPLACE")


def rigid(target, arm, bone):
    """All of `target` follows one bone."""
    g = target.vertex_groups.get(bone) or target.vertex_groups.new(name=bone)
    g.add(list(range(len(target.data.vertices))), 1.0, "REPLACE")
    mod = target.modifiers.new("Armature", "ARMATURE")
    mod.object = arm
    target.parent = arm


def mesh_object(name, bm, material):
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    mesh.materials.append(material)
    for p in mesh.polygons:
        p.use_smooth = True
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def dome(center, radii, cut=0.0, segments=24, rings=10, flare=0.0):
    """The top of an ellipsoid above height cut (as a fraction of the z radius), optional flared rim."""
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    bmesh.ops.create_uvsphere(bm, u_segments=segments, v_segments=rings * 2, radius=1.0, calc_uvs=True)
    gone = [v for v in bm.verts if v.co.z < cut - 1e-4]
    bmesh.ops.delete(bm, geom=gone, context="VERTS")
    for v in bm.verts:
        z = v.co.z
        rim = max(0.0, 1 - (z - cut) / 0.25) if flare else 0.0
        v.co = Vector((v.co.x * radii[0] * (1 + flare * rim), v.co.y * radii[1] * (1 + flare * rim), (z - cut) * radii[2]))
    # Give the shell a thickness so its edge reads.
    bm.normal_update()
    edge = [e for e in bm.edges if e.is_boundary]
    if edge:
        r = bmesh.ops.extrude_edge_only(bm, edges=edge)
        for v in [g for g in r["geom"] if isinstance(g, bmesh.types.BMVert)]:
            v.co.z -= 0.012
            v.co.x *= 0.97
            v.co.y *= 0.97
    bmesh.ops.translate(bm, vec=Vector(center), verts=bm.verts)
    return bm


def disc(center, radii, height=0.006, segments=28):
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    bmesh.ops.create_cone(bm, cap_ends=True, segments=segments, radius1=1.0, radius2=1.0, depth=height, calc_uvs=True)
    for v in bm.verts:
        v.co = Vector((v.co.x * radii[0], v.co.y * radii[1], v.co.z))
    bmesh.ops.translate(bm, vec=Vector(center), verts=bm.verts)
    return bm


def box(center, size, bevel=0.006, rot=None):
    bm = bmesh.new()
    bm.loops.layers.uv.new("UVMap")
    bmesh.ops.create_cube(bm, size=1.0, calc_uvs=True)
    bmesh.ops.scale(bm, vec=Vector(size), verts=bm.verts)
    if bevel:
        bmesh.ops.bevel(bm, geom=bm.edges[:] + bm.verts[:], offset=bevel, segments=2, affect="EDGES")
    if rot is not None:
        bmesh.ops.rotate(bm, matrix=rot, verts=bm.verts)
    bmesh.ops.translate(bm, vec=Vector(center), verts=bm.verts)
    return bm


def merge(*bms):
    out = bmesh.new()
    for b in bms:
        mesh = bpy.data.meshes.new("tmp")
        b.to_mesh(mesh)
        b.free()
        out.from_mesh(mesh)
        bpy.data.meshes.remove(mesh)
    return out


# ---------------------------------------------------------------------------------------------- face

def joint(arm, name):
    return arm.data.bones[name].head_local.copy() if name in arm.data.bones else None


def face_colours(body, arm, male, landmarks):
    """Vertex colours of the skin (alpha 0 marks it for the instance's skin tone): darker lips, eyebrows,
    eye sockets, a shadow of stubble on men; everything else a light neutral the skin tone multiplies."""
    eyes = landmarks["eyes"]
    mouth = landmarks["mouth"]
    nose = landmarks["nose"]
    front_y = mouth.y

    def col(v):
        p = v.co
        c = np.array([0.80, 0.70, 0.64])
        # Lips: an ellipse round the mouth, on the front of the face.
        d = ((p.x - mouth.x) / 0.026) ** 2 + ((p.z - mouth.z) / 0.0085) ** 2
        if d < 1 and p.y < front_y + 0.02:
            c = c * (1 - 0.35 * (1 - d)) + np.array([0.55, 0.22, 0.22]) * 0.35 * (1 - d)
        for e in eyes:
            # Brows: a band above each eye.
            bz = e.z + 0.022
            d = ((p.x - e.x) / 0.03) ** 2 + ((p.z - bz - 0.004 * (1 - ((p.x - e.x) / 0.03) ** 2)) / 0.0055) ** 2
            if d < 1 and p.y < e.y + 0.01:
                c = c * (0.35 + 0.65 * d)
            # Sockets: a little shadow round the eye.
            d = ((p.x - e.x) / 0.03) ** 2 + ((p.z - e.z) / 0.02) ** 2
            if d < 1:
                c = c * (0.9 + 0.1 * d)
        if male:
            # Stubble: chin, jaw and upper lip.
            if p.z < nose.z - 0.01 and p.y < front_y + 0.06 and abs(p.x - mouth.x) < 0.07 and p.z > mouth.z - 0.075:
                c = c * 0.88
        return (*_srgb_to_linear(c), 0.0)
    return col
