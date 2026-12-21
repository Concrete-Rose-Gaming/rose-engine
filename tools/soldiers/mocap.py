"""Motion capture onto the MakeHuman skeleton: CMU BVH clips (http://mocap.cs.cmu.edu, free for any use)
retargeted by matching each mapped bone's rotation away from its rest pose, after lining the two rest poses up
bone by bone. Cycles are cut where the pose repeats and turned to walk in place facing forward.
"""
import math
import numpy as np
import bpy
from mathutils import Matrix, Quaternion, Vector

# CMU joint -> MakeHuman bone. Unlisted MakeHuman bones (twists, fingers, face) follow their parents.
CMU_TO_MH = {
    "Hips": "root",
    "LowerBack": "spine05",
    "Spine": "spine03",
    "Spine1": "spine01",
    "Neck": "neck01",
    "Neck1": "neck03",
    "Head": "head",
    "LeftShoulder": "clavicle.L", "LeftArm": "upperarm01.L", "LeftForeArm": "lowerarm01.L", "LeftHand": "wrist.L",
    "RightShoulder": "clavicle.R", "RightArm": "upperarm01.R", "RightForeArm": "lowerarm01.R", "RightHand": "wrist.R",
    "LeftUpLeg": "upperleg01.L", "LeftLeg": "lowerleg01.L", "LeftFoot": "foot.L",
    "RightUpLeg": "upperleg01.R", "RightLeg": "lowerleg01.R", "RightFoot": "foot.R",
}


def import_bvh(path):
    before = set(bpy.data.objects)
    bpy.ops.import_anim.bvh(filepath=path, axis_forward="-Z", axis_up="Y", rotate_mode="NATIVE", global_scale=1.0,
                            update_scene_fps=False, update_scene_duration=False, use_fps_scale=False)
    src = next(o for o in bpy.data.objects if o not in before)
    return src


def _frame(a, b):
    """An orthonormal frame (columns) from a main direction a and a second direction b."""
    x = a.normalized()
    z = x.cross(b)
    if z.length < 1e-6:
        z = x.cross(Vector((0, 0, 1)) if abs(x.z) < 0.9 else Vector((1, 0, 0)))
    z.normalize()
    return Matrix((x, z.cross(x), z)).transposed()


def _rest_dir(bone):
    return (bone.tail_local - bone.head_local).normalized()


def _child_dir(bone):
    """Where the bone points: at its first child's head if it has one (BVH bones), else its own tail."""
    if bone.children:
        d = bone.children[0].head_local - bone.head_local
        if d.length > 1e-6:
            return d.normalized()
    return _rest_dir(bone)


def sample_source(src, frames, mapping=None, hips_name="Hips"):
    """World rotation (3x3) of every mapped source joint and the hips position, per frame."""
    scene = bpy.context.scene
    rots = {j: [] for j in (mapping or CMU_TO_MH) if j in src.pose.bones}
    hips = []
    for f in frames:
        scene.frame_set(f)
        for j in rots:
            rots[j].append((src.matrix_world @ src.pose.bones[j].matrix).to_3x3().normalized())
        hips.append(src.matrix_world @ src.pose.bones[hips_name].head)
    return rots, hips


def retarget(src, dst, frames, name, in_place=True, face_forward=True, keep_height=True, start_frame=1, hook=None,
             mapping=None, hips_name="Hips", leg=("LeftUpLeg", "LeftLeg", "LeftFoot"), free=("weapon",),
             src_dir_of=None, seconds=None):
    """Make action `name` on armature `dst` from the CMU armature `src` over `frames` (source frame numbers).
    hook(world, i), if given, may change the armature-space bone matrices of frame i (e.g. arms on a rifle).
    Bones named in `free` may leave their parent (a rifle that is dropped): they get location keys too.
    src_dir_of(bone) says where a source bone points at rest (default: at its first child, as in BVH files).
    seconds[target bone] = (target direction, source direction): a second direction, square to the bone, that the
    two rest poses share (a palm's normal, the way the body faces), so the bone's roll lines up too and not only
    where it points. Without it the smallest turn between the two rest directions is used."""
    mapping = mapping or CMU_TO_MH
    rots, hips = sample_source(src, frames, mapping, hips_name)
    mw = src.matrix_world.to_3x3()
    # Rest frames of the source, in world space, and directions for lining the rest poses up.
    src_rest = {j: (mw @ src.data.bones[j].matrix_local.to_3x3()).normalized() for j in rots}
    src_dir = {j: (mw @ (src_dir_of or _child_dir)(src.data.bones[j])).normalized() for j in rots}

    hips = np.array([tuple(h) for h in hips])
    # Facing: turn so the overall travel (or the hips' forward) points along -Y, the front of a Blender character.
    yaw = Matrix.Identity(3)
    if face_forward:
        travel = hips[-1] - hips[0]
        travel[2] = 0
        if np.linalg.norm(travel[:2]) > 0.2 * (hips[:, 2].mean() + 1e-6):
            heading = math.atan2(travel[0], -travel[1])
        else:  # standing still: use where the hips face at the start
            m = rots[hips_name][0] @ src_rest[hips_name].inverted()
            f = m @ Vector((0, -1, 0))
            heading = math.atan2(f.x, -f.y)
        yaw = Matrix.Rotation(-heading, 3, "Z")

    db = dst.data.bones
    tgt_rest = {b.name: b.matrix_local.to_3x3().normalized() for b in db}
    # Line each mapped target bone's rest direction up with its source joint's.
    align = {}
    for j, b in mapping.items():
        if j not in rots or b not in db:
            continue
        if j == hips_name:
            align[b] = Matrix.Identity(3)
            continue
        if seconds and b in seconds:
            dst_second, src_second = seconds[b]
            align[b] = _frame(src_dir[j], src_second) @ _frame(_rest_dir(db[b]), dst_second).inverted()
            continue
        q = _rest_dir(db[b]).rotation_difference(src_dir[j])
        align[b] = q.to_matrix()
    # Size: CMU units are not metres, and people differ. Scale by leg length (hip to ankle).
    def leg_length(bones, up, knee, ankle, mw4):
        p = [mw4 @ bones[n].head_local for n in (up, knee, ankle)]
        return (p[1] - p[0]).length + (p[2] - p[1]).length
    leg_names = leg
    src_leg = leg_length(src.data.bones, *leg_names, src.matrix_world)
    dst_leg = leg_length(db, "upperleg01.L", "lowerleg01.L", "foot.L", Matrix.Identity(4))
    ratio = dst_leg / src_leg if src_leg > 1e-6 else 1.0

    start = hips[0].copy()
    n = len(frames)
    if in_place and n > 1:
        drift = (hips[-1] - hips[0]) / (n - 1)
    else:
        drift = np.zeros(3)

    action = bpy.data.actions.new(name)
    dst.animation_data_create()
    dst.animation_data.action = action
    order = []
    def visit(b):
        order.append(b)
        for c in b.children:
            visit(c)
    for b in db:
        if b.parent is None:
            visit(b)
    pb = dst.pose.bones
    for p in pb:
        p.rotation_mode = "QUATERNION"
    inv_rest_local = {}
    for b in order:
        local = (b.parent.matrix_local.inverted() @ b.matrix_local) if b.parent else b.matrix_local.copy()
        inv_rest_local[b.name] = (local, local.inverted())

    b2j = {b: j for j, b in mapping.items() if j in rots and b in db}

    def pose_at(i, lift):
        world = {}
        for b in order:
            local, _ = inv_rest_local[b.name]
            parent = world[b.parent.name] if b.parent else Matrix.Identity(4)
            if b.name in b2j:
                j = b2j[b.name]
                delta = yaw @ rots[j][i] @ src_rest[j].inverted()
                rot = delta @ align[b.name] @ tgt_rest[b.name]
                if b.parent is None:
                    h = (hips[i] - start - drift * i) if in_place else (hips[i] - start)
                    h = Vector(yaw @ Vector(h)) * ratio
                    pos = Vector((b.head_local.x + h.x, b.head_local.y + h.y, hips[i][2] * ratio + lift))
                else:
                    pos = (parent @ local).translation
                world[b.name] = Matrix.LocRotScale(pos, rot.to_quaternion(), Vector((1, 1, 1)))
            else:
                world[b.name] = parent @ local
        return world

    # The lowest the ankles get over the clip is where they stand: put that on the ground, at the rest ankle height.
    ankle_rest = min(db["foot.L"].head_local.z, db["foot.R"].head_local.z)
    lowest = min(min(w["foot.L"].translation.z, w["foot.R"].translation.z) for w in (pose_at(i, 0.0) for i in range(n)))
    lift = ankle_rest - lowest if keep_height else 0.0
    for i, f in enumerate(frames):
        world = pose_at(i, lift)
        if hook is not None:
            hook(world, i)
        for b in order:
            local, local_inv = inv_rest_local[b.name]
            parent = world[b.parent.name] if b.parent else Matrix.Identity(4)
            basis = local_inv @ parent.inverted() @ world[b.name]
            loc, q, _ = basis.decompose()
            p = pb[b.name]
            p.rotation_quaternion = q
            moves = b.parent is None or b.name in free
            p.location = loc if moves else Vector((0, 0, 0))
            p.keyframe_insert("rotation_quaternion", frame=start_frame + i)
            if moves:
                p.keyframe_insert("location", frame=start_frame + i)
    return action


def joint_positions(src, frames, joints=("LeftFoot", "RightFoot", "LeftHand", "RightHand", "Head")):
    """Positions of some joints relative to the hips, for finding where a cycle repeats."""
    scene = bpy.context.scene
    out = []
    for f in frames:
        scene.frame_set(f)
        h = src.matrix_world @ src.pose.bones["Hips"].head
        out.append(np.concatenate([np.array(tuple(src.matrix_world @ src.pose.bones[j].head - h)) for j in joints]))
    return np.array(out)


def find_cycle(src, first, last, min_len, max_len, step=1):
    """The frame pair (a, b) inside first..last, b - a between min_len and max_len, whose poses match best."""
    frames = list(range(first, last + 1, step))
    p = joint_positions(src, frames)
    v = np.gradient(p, axis=0)
    best = (1e18, first, first + min_len)
    for ia in range(len(frames)):
        for ib in range(ia + min_len // step, min(len(frames), ia + max_len // step + 1)):
            d = np.linalg.norm(p[ia] - p[ib]) + 3.0 * np.linalg.norm(v[ia] - v[ib])
            if d < best[0]:
                best = (d, frames[ia], frames[ib])
    return best[1], best[2], best[0]
