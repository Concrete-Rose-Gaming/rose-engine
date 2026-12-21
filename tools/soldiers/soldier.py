"""One soldier: a MakeHuman body dressed in a unit's kit, holding its rifle, ready to export with its clips.

The kits follow the units of Project 4X-2 (the same caps, helmets, vests and armbands as the figures they replace).
Armbands and a few marks are 'paint': the game colours them in the faction's colour. Skin is coloured per soldier.
"""
import math, os
import numpy as np
import bpy, bmesh
from mathutils import Matrix, Vector
import mh, outfit, poses, weapons, clips, mixamo
from rig import Rig, add_weapon_bone

# sRGB colours
OLIVE = (0.33, 0.33, 0.22)
OD_DARK = (0.22, 0.23, 0.16)
TAN = (0.62, 0.55, 0.42)
COYOTE = (0.52, 0.44, 0.32)
BROWN = (0.36, 0.27, 0.19)
BLACK = (0.08, 0.08, 0.09)
CHARCOAL = (0.18, 0.18, 0.2)
NAVY = (0.14, 0.17, 0.25)
DENIM = (0.20, 0.27, 0.40)
GREY = (0.42, 0.42, 0.42)
WHITE = (0.86, 0.85, 0.82)
RED = (0.62, 0.1, 0.08)
BUTTERNUT = (0.55, 0.45, 0.30)
STEEL = (0.45, 0.46, 0.48)
WOODLAND = [(0.40, 0.42, 0.30), (0.27, 0.32, 0.20), (0.36, 0.28, 0.20), (0.12, 0.12, 0.10)]
MULTICAM = [(0.56, 0.52, 0.40), (0.42, 0.44, 0.30), (0.45, 0.36, 0.25), (0.62, 0.58, 0.46), (0.3, 0.24, 0.18)]

# Unit kits. jacket/trousers: (pattern, colours). head: helmet, cap, boonie, brim, beret, none.
KITS = {
    "Militia":      dict(jacket=("plaid", [(0.45, 0.14, 0.12), (0.12, 0.1, 0.1)]), trousers=("denim", [DENIM]), boots=BROWN, head="cap", head_color=CHARCOAL, gun="hunting"),
    "Rangers":      dict(jacket=("camo", WOODLAND), trousers=("camo", WOODLAND), boots=BLACK, head="boonie", head_color=OD_DARK, pack=OLIVE, gun="carbine"),
    "BlockGuard":   dict(jacket=("plain", [BLACK]), trousers=("denim", [DENIM]), boots=BLACK, head="cap", head_color=BLACK, gun="ak"),
    "BluffGuard":   dict(jacket=("plain", [NAVY]), trousers=("plain", [CHARCOAL]), boots=BLACK, head="helmet", head_color=STEEL, vest=CHARCOAL, gun="carbine"),
    "Regulars":     dict(jacket=("multicam", MULTICAM), trousers=("multicam", MULTICAM), boots=COYOTE, head="helmet", head_color=COYOTE, vest=COYOTE, pack=COYOTE, gun="carbine", gloves=COYOTE),
    "Commandos":    dict(jacket=("plain", [OD_DARK]), trousers=("plain", [OD_DARK]), boots=BLACK, head="beret", head_color=(0.12, 0.2, 0.12), vest=BLACK, gun="carbine", gloves=BLACK, mask=True),
    "RedGuards":    dict(jacket=("plain", [OLIVE]), trousers=("plain", [BROWN]), boots=BLACK, head="cap", head_color=RED, gun="ak"),
    "Partisans":    dict(jacket=("plain", [BROWN]), trousers=("plain", [OD_DARK]), boots=BROWN, head="boonie", head_color=OLIVE, pack=TAN, gun="hunting"),
    "Mountaineers": dict(jacket=("camo", WOODLAND), trousers=("plain", [BROWN]), boots=BROWN, head="brim", head_color=BROWN, pack=TAN, gun="hunting"),
    "Faithful":     dict(jacket=("plain", [GREY]), trousers=("plain", [CHARCOAL]), boots=BLACK, head="none", head_color=None, tabard=True, gun="ak"),
    "Troopers":     dict(jacket=("plain", [(0.5, 0.45, 0.36)]), trousers=("plain", [(0.36, 0.34, 0.30)]), boots=BLACK, head="brim", head_color=(0.5, 0.44, 0.33), vest=CHARCOAL, gun="carbine"),
}

BODIES = {
    # name: MakeHuman sliders. Skin tone is set per soldier in the game, height varies by scaling.
    "man": dict(gender=1.0, age=29, muscle=0.65, weight=0.52, height=0.53, race={"african": 0.5, "asian": 0.1, "caucasian": 0.4}),
    "woman": dict(gender=0.0, age=27, muscle=0.6, weight=0.46, height=0.55, race={"african": 0.5, "asian": 0.1, "caucasian": 0.4}),
}

GUNS = {"carbine": weapons.carbine, "ak": weapons.kalashnikov, "hunting": weapons.hunting_rifle}


def build_body(body_name):
    """Body, armature (game skeleton plus the weapon bone) and the landmarks of its face."""
    p = BODIES[body_name]
    v = mh.morphed_vertices(**p)
    body, remap = mh.make_body("body", v)
    arm = mh.make_skeleton("rig", v, keep=clips.keep_bone)
    mh.bind(body, arm, remap, keep=clips.keep_bone)
    add_weapon_bone(arm)
    rig = Rig(arm)
    # With Mixamo's animations the rifle sits in the hand the way their aiming pose holds it.
    wl = mixamo.grip(body_name, arm) if mixamo.available() else poses.weapon_local(rig)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    arm.data.edit_bones["weapon"].matrix = rig.rest["wrist.R"] @ wl
    bpy.ops.object.mode_set(mode="OBJECT")
    j = mh.joints(v)
    marks = {
        "eyes": [j["eye.L____head"], j["eye.R____head"]],
        "mouth": sum((j[k] for k in j if k.startswith("oris") and k.endswith("____head")), Vector()) / max(1, sum(1 for k in j if k.startswith("oris") and k.endswith("____head"))),
    }
    marks["nose"] = (marks["eyes"][0] + marks["eyes"][1]) / 2 * 0.5 + marks["mouth"] * 0.5
    return body, arm, v, marks, p["gender"] > 0.5


def eyes(arm, mh_verts):
    """MakeHuman's eyes fitted to this face, coloured from their texture, riding on the head."""
    path, verts = mh.fit_proxy(os.path.join(mh.MH, "eyes", "high-poly", "high-poly.mhclo"), mh_verts)
    ev, uvs, faces = mh.load_obj(path)
    pos = mh.to_blender(verts)
    bm = bmesh.new()
    bv = [bm.verts.new(Vector(p)) for p in pos]
    uv_of = {}
    for vi, ti, _ in faces:
        try:
            bm.faces.new([bv[i] for i in vi])
        except ValueError:
            pass
        for i, t in zip(vi, ti):
            uv_of.setdefault(i, uvs[t] if t >= 0 else (0.5, 0.5))
    m = outfit.plain_material("eye", (1, 1, 1), roughness=0.15)
    obj = outfit.mesh_object("eyes", bm, m)
    tex = bpy.data.images.load(os.path.join(mh.MH, "eyes", "materials", "brown_eye.png"))
    w, h = tex.size
    px = np.array(tex.pixels[:]).reshape(h, w, 4)

    def col(v):
        u, vv = uv_of.get(v.index, (0.5, 0.5))
        c = px[int(min(h - 1, vv * h)), int(min(w - 1, u * w))][:3]
        return (*c, 1.0)
    outfit.set_alpha(obj, col)
    outfit.rigid(obj, arm, "head")
    return obj


def dress(body, arm, kit, marks, male, seed=1):
    """Cut the body into skin and garments for this kit; add the gear. Returns the new objects."""
    regions, sums = outfit.vertex_regions(body)
    co = [v.co.copy() for v in body.data.vertices]
    # Where the chest's front and the back are, and the crown, before the skin under the clothes goes.
    chest_z = arm.data.bones["spine01"].head_local.z
    band = [c for c in co if abs(c.z - chest_z) < 0.05 and abs(c.x) < 0.1]
    marks["front"] = min(c.y for c in band) - 0.012
    marks["back"] = max(c.y for c in band) + 0.012
    marks["crown"] = max(c.z for c in co)
    root_z = arm.data.bones["root"].head_local.z
    neck_z = arm.data.bones["neck01"].head_local.z
    hem = root_z - 0.07
    boot_top = 0.27 * (root_z / 0.95)
    hand_w = lambda i: sums[i].get("hand", 0)
    arm_reg = lambda i: regions[i] == "arm" or (regions[i] == "hand" and hand_w(i) < 0.75 and kit.get("gloves") is None)

    def in_jacket(i):
        r = regions[i]
        if r in ("torso", "arm"):
            return True
        if r == "hand":
            return hand_w(i) < 0.55
        if r == "neck":
            return co[i].z < neck_z + 0.035
        if r in ("hips", "legs"):
            return co[i].z > hem
        return False

    def in_trousers(i):
        return regions[i] in ("hips", "legs", "torso") and co[i].z <= hem + 0.06 and co[i].z > boot_top - 0.03

    def in_boots(i):
        return regions[i] in ("feet", "legs") and co[i].z <= boot_top + 0.02

    def in_gloves(i):
        return kit.get("gloves") is not None and regions[i] == "hand" and hand_w(i) >= 0.55

    polys = body.data.polygons
    # A face goes to the first garment that claims any of its corners (boots over trousers over jacket), so the
    # garments meet with no skin showing between them.
    sets = {k: [False] * len(polys) for k in ("boots", "gloves", "trousers", "jacket")}
    tests = {"boots": in_boots, "gloves": in_gloves, "trousers": in_trousers, "jacket": in_jacket}
    for p in polys:
        for k, test in tests.items():
            if any(test(i) for i in p.vertices):
                sets[k][p.index] = True
                break
    # The vest is cut from the torso before the skin goes, so it can follow its shape.
    vest_faces = None
    if kit.get("vest"):
        shoulder_z = arm.data.bones["clavicle.L"].head_local.z
        waist_z = arm.data.bones["spine04"].head_local.z
        vest_faces = [all(regions[i] == "torso" and waist_z - 0.06 < co[i].z < shoulder_z - 0.03 for i in p.vertices) for p in polys]
    # The boot's shaft is cut from the shin, so it bends with the leg and not the foot, and reaches over the
    # bottom of the trousers so no gap opens when the ankle flexes.
    shaft_top = boot_top + 0.05
    shaft_faces = [all(regions[i] in ("legs", "feet") and 0.1 < co[i].z <= shaft_top for i in p.vertices) for p in polys]
    full = outfit.copy_faces(body, "weights", lambda f: True)
    made = []
    thick = {"jacket": 0.012, "trousers": 0.008, "boots": 0.012, "gloves": 0.003}
    for name, keep in sets.items():
        if not any(keep) or name == "boots":
            continue
        g = outfit.copy_faces(body, name, lambda f, keep=keep: keep[f])
        if name == "jacket":
            # Thicker over the chest and back, a collar at the neck, loose sleeves.
            outfit.inflate(g, lambda c: 0.017 + (0.012 if c.z > hem + 0.25 and abs(c.x) < 0.2 else 0.0) + (0.008 if c.z > neck_z - 0.02 else 0), smooth=10)
        elif name == "boots":
            # Smooth the toes away and give the boot a thick sole.
            outfit.inflate(g, lambda c: 0.014 + (0.01 if c.z < 0.03 else 0.0), smooth=40, lam=0.9)
        elif name == "trousers":
            # Loose in the thigh, gathered at the boot.
            outfit.inflate(g, lambda c: 0.012 + 0.012 * max(0.0, min(1.0, (c.z - boot_top) / 0.25)), smooth=10)
        else:
            outfit.inflate(g, thick[name], smooth=6)
        made.append(g)
    covered = [any(s[k] for s in sets.values()) for k in range(len(polys))]
    # The skin left: head, neck and hands (cut what the clothes cover, so nothing pokes through).
    bm = bmesh.new()
    bm.from_mesh(body.data)
    bm.faces.ensure_lookup_table()
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if covered[f.index]], context="FACES")
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
    bm.to_mesh(body.data)
    bm.free()

    # Materials and textures.
    seed = hash(str(kit)) % 1000
    jp, jc = kit["jacket"]
    tp, tc = kit["trousers"]
    alb, hgt = outfit.fabric(jc, jp, seed=seed)
    jacket_mat = outfit.textured_material("jacket", alb, hgt, roughness=0.85, normal_strength=0.8)
    if (tp, tc) == (jp, jc):
        trousers_mat = jacket_mat
    else:
        alb, hgt = outfit.fabric(tc, tp, seed=seed + 1)
        trousers_mat = outfit.textured_material("trousers", alb, hgt, roughness=0.85, normal_strength=0.8)
    boot_mat = outfit.plain_material("boots", kit["boots"], roughness=0.55)
    glove_mat = outfit.plain_material("gloves", kit.get("gloves") or BLACK, roughness=0.7)
    skin_mat = outfit.plain_material("skin", (1, 1, 1), roughness=0.55)
    mats = {"jacket": jacket_mat, "trousers": trousers_mat, "boots": boot_mat, "gloves": glove_mat}
    for g in made:
        g.data.materials.clear()
        g.data.materials.append(mats[g.name.split(".")[0]])
        outfit.set_alpha(g, lambda v: (1, 1, 1, 1))
    body.data.materials.clear()
    body.data.materials.append(skin_mat)
    outfit.set_alpha(body, outfit.face_colours(body, arm, male and not kit.get("mask"), marks))

    for side in ("L", "R"):
        made.append(boot(full, arm, side, 0.15, kit["boots"]))
    shaft = outfit.copy_faces(full, "boot_shafts", lambda f: shaft_faces[f])
    outfit.inflate(shaft, lambda c: 0.02 + 0.004 * max(0.0, (c.z - boot_top) / 0.05), smooth=12, lam=0.7)
    shaft.data.materials.clear()
    shaft.data.materials.append(outfit.plain_material(f"boots_{kit['boots']}", kit["boots"], roughness=0.5))
    outfit.set_alpha(shaft, lambda q: (1, 1, 1, 1))
    made.append(shaft)
    if vest_faces is not None and any(vest_faces):
        v = outfit.copy_faces(full, "vest", lambda f: vest_faces[f])
        outfit.inflate(v, 0.045, smooth=25, lam=0.8)
        v.data.materials.clear()
        v.data.materials.append(webbing("vest", kit["vest"]))
        outfit.set_alpha(v, lambda q: (1, 1, 1, 1))
        made.append(v)
    made += gear(full, arm, kit, marks)
    bpy.data.objects.remove(full)
    return made


def webbing(name, color):
    """Nylon load-bearing gear: rows of webbing, worn and dirty."""
    alb, hgt = outfit.fabric([color], "plain", seed=len(name))
    rows = (np.arange(outfit.TEX) // 18) % 3 == 0
    alb[rows] *= 0.8
    hgt[rows] += 0.35
    return outfit.textured_material(name, alb, hgt, roughness=0.9, normal_strength=1.2)


def boot(full, arm, side, top, color):
    """A laced boot: a rounded foot with a thick sole and a shaft up the shin, bending with the ankle."""
    foot = arm.data.bones[f"foot.{side}"]
    ankle = foot.head_local
    toe = foot.tail_local
    fwd = Vector((toe.x - ankle.x, toe.y - ankle.y, 0)).normalized()
    length = (Vector((toe.x, toe.y, 0)) - Vector((ankle.x, ankle.y, 0))).length
    heel_y = -0.075
    toe_y = length + 0.06
    mid = (heel_y + toe_y) / 2
    sole = outfit.box(Vector((0, mid, 0.018)), (0.105, toe_y - heel_y + 0.01, 0.036), bevel=0.012)
    upper = outfit.box(Vector((0, mid - 0.01, 0.065)), (0.098, toe_y - heel_y - 0.01, 0.08), bevel=0.035)
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=False, segments=14, radius1=0.058, radius2=0.054, depth=top - 0.06)
    bmesh.ops.translate(bm, vec=Vector((0, -0.01, 0.06 + (top - 0.06) / 2)), verts=bm.verts)
    b = outfit.merge(sole, upper, bm)
    # Turn to where the foot points and move under the ankle.
    turn = Vector((0, 1, 0)).rotation_difference(Vector((-fwd.x, -fwd.y, 0))).to_matrix().to_4x4()
    bmesh.ops.transform(b, matrix=turn, verts=b.verts)
    bmesh.ops.translate(b, vec=Vector((ankle.x, ankle.y, 0)), verts=b.verts)
    m = outfit.plain_material(f"boots_{color}", color, roughness=0.5)
    o = outfit.mesh_object(f"boot.{side}", b, m)
    outfit.transfer_weights(o, full)
    mod = o.modifiers.new("Armature", "ARMATURE")
    mod.object = arm
    o.parent = arm
    outfit.set_alpha(o, lambda v: (1, 1, 1, 1))
    return o


def gear(body, arm, kit, marks):
    """Headgear, vest and pouches, pack, armbands, tabard."""
    out = []
    head = arm.data.bones["head"]
    hz = head.head_local.z
    eyes = marks["eyes"]
    eye_z = (eyes[0].z + eyes[1].z) / 2
    top = marks["crown"]
    centre_y = (eyes[0].y + eyes[1].y) / 2 + 0.075  # the middle of the skull, behind the eyes
    skull = Vector((0, centre_y, eye_z + 0.01))
    hc = kit.get("head_color")

    def add(name, bm, mat, bone=None, alpha=1.0):
        o = outfit.mesh_object(name, bm, mat)
        if bone:
            outfit.rigid(o, arm, bone)
        else:
            outfit.transfer_weights(o, body)
            mod = o.modifiers.new("Armature", "ARMATURE")
            mod.object = arm
            o.parent = arm
        outfit.set_alpha(o, lambda v: (1, 1, 1, alpha))
        out.append(o)
        return o

    kind = kit["head"]
    if kind == "helmet":
        alb, hgt = outfit.fabric([hc], "plain", seed=3, weave=0.3)
        m = outfit.textured_material("helmet", alb, hgt, roughness=0.75, normal_strength=0.6)
        add("helmet", outfit.dome(skull + Vector((0, 0.005, -0.03)), (0.122, 0.135, top - eye_z + 0.04), cut=0.0, flare=0.08), m, "head")
        add("helmet_band", outfit.dome(skull + Vector((0, 0.005, -0.012)), (0.125, 0.138, 0.03), cut=0.55), outfit.plain_material("paint", (1, 1, 1), 0.7), "head", alpha=0.5)
    elif kind == "cap":
        m = outfit.plain_material("cap", hc, roughness=0.8)
        add("cap", outfit.dome(skull + Vector((0, 0.0, 0.0)), (0.105, 0.115, top - eye_z - 0.0), cut=0.0), m, "head")
        add("bill", outfit.disc(skull + Vector((0, -0.12, 0.0)), (0.08, 0.065), height=0.008), m, "head")
    elif kind == "boonie":
        m = outfit.plain_material("boonie", hc, roughness=0.9)
        add("boonie", outfit.merge(outfit.dome(skull + Vector((0, 0, 0.005)), (0.108, 0.118, top - eye_z), cut=0.0),
                                   outfit.disc(skull + Vector((0, 0, 0.0)), (0.17, 0.17), height=0.006)), m, "head")
    elif kind == "brim":
        m = outfit.plain_material("brim", hc, roughness=0.85)
        add("brim", outfit.merge(outfit.dome(skull + Vector((0, 0, 0.005)), (0.106, 0.116, top - eye_z + 0.035), cut=0.0),
                                 outfit.disc(skull + Vector((0, 0, 0.0)), (0.2, 0.2), height=0.006)), m, "head")
    elif kind == "beret":
        m = outfit.plain_material("beret", hc, roughness=0.9)
        b = outfit.dome(skull + Vector((-0.015, 0.0, 0.035)), (0.115, 0.12, 0.06), cut=0.0)
        bmesh.ops.rotate(b, matrix=Matrix.Rotation(math.radians(14), 3, "Y"), verts=b.verts, cent=skull)
        add("beret", b, m, "head")
    if kit.get("mask"):
        m = outfit.plain_material("mask", BLACK, roughness=0.9)
        mouth = marks["mouth"]
        add("mask", outfit.dome(Vector((0, centre_y - 0.015, mouth.z - 0.06)), (0.1, 0.105, eye_z - mouth.z + 0.03), cut=0.0), m, "head")

    chest = arm.data.bones["spine01"].head_local
    waist = arm.data.bones["spine03"].head_local
    front, back = marks["front"], marks["back"]
    if kit.get("vest"):
        m = webbing("pouch", kit["vest"])
        pouches = [outfit.box(Vector((x, front - 0.055, waist.z + 0.05)), (0.065, 0.04, 0.11), bevel=0.008) for x in (-0.085, 0.0, 0.085)]
        add("pouches", outfit.merge(*pouches), m, "spine03")
    if kit.get("pack"):
        m = webbing("pack", kit["pack"])
        add("pack", outfit.box(Vector((0, back + 0.1, chest.z - 0.1)), (0.3, 0.16, 0.42), bevel=0.04), m, "spine02")
    if kit.get("tabard"):
        white = outfit.plain_material("tabard", WHITE, roughness=0.9)
        red = outfit.plain_material("cross", RED, roughness=0.9)
        for y, sgn in ((front - 0.025, -1), (back + 0.025, 1)):
            add("tabard", outfit.box(Vector((0, y, waist.z - 0.02)), (0.3, 0.012, 0.62), bevel=0.004), white)
            add("cross", outfit.merge(outfit.box(Vector((0, y + 0.008 * sgn, waist.z + 0.02)), (0.05, 0.006, 0.34), bevel=0.0),
                                      outfit.box(Vector((0, y + 0.008 * sgn, waist.z + 0.1)), (0.22, 0.006, 0.05), bevel=0.0)), red)
    # Armbands in the faction's colour, on both upper arms.
    paint = outfit.plain_material("paint", (1, 1, 1), 0.7)
    for side in ("L", "R"):
        b = arm.data.bones[f"upperarm01.{side}"]
        a, c = b.head_local, arm.data.bones[f"lowerarm01.{side}"].head_local
        mid = a.lerp(c, 0.55)
        d = (c - a).normalized()
        bm = bmesh.new()
        bmesh.ops.create_cone(bm, cap_ends=False, segments=16, radius1=0.052, radius2=0.048, depth=0.06)
        bmesh.ops.transform(bm, matrix=Vector((0, 0, 1)).rotation_difference(d).to_matrix().to_4x4(), verts=bm.verts)
        bmesh.ops.translate(bm, vec=mid, verts=bm.verts)
        add(f"armband.{side}", bm, paint, f"upperarm01.{side}", alpha=0.5)
    return out


def add_muzzle_bone(arm, spec):
    """A bone at the muzzle, riding on the weapon, so the game can put the flash where the barrel ends."""
    rest = arm.data.bones["weapon"].matrix_local.copy()
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm.data.edit_bones.new("muzzle")
    tip = rest @ spec["muzzle"]
    eb.head = tip
    eb.tail = tip + (rest.to_3x3() @ Vector((0, -0.05, 0)))
    eb.parent = arm.data.edit_bones["weapon"]
    eb.use_deform = True
    bpy.ops.object.mode_set(mode="OBJECT")


def arm_gun(arm, gun_name):
    gun, spec = GUNS[gun_name]()
    add_muzzle_bone(arm, spec)
    gun.matrix_world = Rig(arm).rest["weapon"]
    bpy.context.view_layer.objects.active = gun
    bpy.ops.object.select_all(action="DESELECT")
    gun.select_set(True)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    outfit.rigid(gun, arm, "weapon")
    outfit.set_alpha(gun, lambda v: (1, 1, 1, 1))
    return gun, spec


def export(path, animations):
    bpy.ops.object.select_all(action="SELECT")
    kw = dict(filepath=path, export_format="GLB", export_animations=animations, export_image_format="JPEG", export_jpeg_quality=88, export_yup=True)
    if animations:
        kw["export_animation_mode"] = "NLA_TRACKS"
    try:
        bpy.ops.export_scene.gltf(**kw, export_vertex_color="ACTIVE")
    except TypeError:
        bpy.ops.export_scene.gltf(**kw)


def make_lods(ratios=(0.33, 0.1)):
    """Simpler copies of every mesh for far away, named *_lod1, *_lod2 (Forge reads the suffix)."""
    meshes = [o for o in bpy.data.objects if o.type == "MESH" and "_lod" not in o.name]
    for level, ratio in enumerate(ratios, start=1):
        for o in meshes:
            if o.name.startswith("eyes") or (level == 2 and o.name.startswith(("armband", "pouches", "helmet_band", "cross", "mask", "bill"))):
                if not o.name.startswith(("armband",)):
                    continue
            c = o.copy()
            c.data = o.data.copy()
            c.name = f"{o.name}_lod{level}"
            bpy.context.scene.collection.objects.link(c)
            if len(c.data.polygons) > 60:
                d = c.modifiers.new("Decimate", "DECIMATE")
                d.ratio = ratio
                d.use_collapse_triangulate = True
                bpy.ops.object.select_all(action="DESELECT")
                bpy.context.view_layer.objects.active = c
                c.select_set(True)
                bpy.ops.object.modifier_move_to_index(modifier="Decimate", index=0)
                bpy.ops.object.modifier_apply(modifier="Decimate")


def tiny_mesh(arm):
    """A single small triangle on the root bone: an animation library still needs something to draw."""
    bm = bmesh.new()
    a, b, c = (bm.verts.new(v) for v in ((0, 0, 0), (0.01, 0, 0), (0, 0, 0.01)))
    bm.faces.new((a, b, c))
    o = outfit.mesh_object("marker", bm, outfit.plain_material("marker", (1, 1, 1)))
    outfit.rigid(o, arm, "root")
    return o
