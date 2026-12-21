"""Mixamo rifle animations (Pro Rifle Pack, Basic Shooter Pack) on the MakeHuman soldiers.

Mixamo's files may be used in a game but not handed out as they are, so they stay outside the repository: point
MIXAMO_DATA at a folder holding the unzipped packs (any layout; files are found by name). What is committed is the
retargeted result inside the soldiers' animation libraries.

The rifle rides on the right hand the way Mixamo's own setups parent it there; its offset from the hand is read off
the aiming pose, where the rifle points straight ahead. The left hand is then pulled onto each rifle's fore-end, so
any rifle fits. When a soldier dies the rifle leaves the hands and falls to the ground.
"""
import math, os
import bpy
from mathutils import Matrix, Quaternion, Vector
import mocap, poses
from rig import Rig

M = "mixamorig:"
MIXAMO_TO_MH = {
    M + "Hips": "root",
    M + "Spine": "spine05", M + "Spine1": "spine03", M + "Spine2": "spine01",
    M + "Neck": "neck01", M + "Head": "head",
}
for side, s in (("Left", "L"), ("Right", "R")):
    MIXAMO_TO_MH.update({
        f"{M}{side}Shoulder": f"clavicle.{s}", f"{M}{side}Arm": f"upperarm01.{s}", f"{M}{side}ForeArm": f"lowerarm01.{s}",
        f"{M}{side}Hand": f"wrist.{s}",
        f"{M}{side}UpLeg": f"upperleg01.{s}", f"{M}{side}Leg": f"lowerleg01.{s}", f"{M}{side}Foot": f"foot.{s}",
    })
    for finger, n in (("Thumb", 1), ("Index", 2), ("Middle", 3), ("Ring", 4), ("Pinky", 5)):
        for j in (1, 2, 3):
            MIXAMO_TO_MH[f"{M}{side}Hand{finger}{j}"] = f"finger{n}-{j}.{s}"

DATA = os.environ.get("MIXAMO_DATA", os.path.join(os.path.dirname(os.path.abspath(__file__)), ".cache", "mixamo"))

# Game clip name: (Mixamo file, loops). Loops lose their travel; the rest keep it.
CLIPS = {
    "idle": ("idle", True), "aim": ("idle aiming", True), "fire": ("firing rifle", True),
    "walk": ("walk forward", True), "run": ("run forward", True), "sprint": ("sprint forward", True),
    "crouch": ("walk crouching forward", True),
    "kneel": ("idle crouching aiming", True), "kneel_fire": ("idle crouching aiming", True),
    "die": ("death from the front", False), "die_back": ("death from the back", False),
    "die_right": ("death from right", False), "die_head": ("death from front headshot", False),
    "kneel_die": ("death crouching headshot front", False),
}


def find(name):
    for root, _, files in os.walk(DATA):
        for f in files:
            if f.lower() == name.lower() + ".fbx":
                return os.path.join(root, f)
    raise FileNotFoundError(f"Mixamo clip '{name}.fbx' not found under {DATA}")


def available():
    try:
        find("idle aiming")
        return True
    except FileNotFoundError:
        return False


def load(name):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=find(name), automatic_bone_orientation=False, ignore_leaf_bones=True)
    new = [o for o in bpy.data.objects if o not in before]
    arm = next(o for o in new if o.type == "ARMATURE")
    for o in new:
        if o is not arm:
            bpy.data.objects.remove(o)
    return arm


def _palm(points):
    """The normal of a hand's palm from wrist, middle, index and pinky knuckles (same formula for both rigs)."""
    w, mid, idx, pinky = points
    return (mid - w).cross(pinky - idx).normalized()


def seconds(src, arm):
    """Second directions shared by the two rest poses, so arms and hands keep their roll: the palm for the arm,
    hand and fingers, the way the body faces for the rest, straight up for the feet (which point forward)."""
    mw = src.matrix_world
    s_at = lambda n: mw @ src.data.bones[M + n].head_local
    d_at = lambda n: arm.data.bones[n].head_local
    out = {}
    forward, up = Vector((0, -1, 0)), Vector((0, 0, 1))
    for side, s in (("Left", "L"), ("Right", "R")):
        sp = _palm([s_at(f"{side}Hand{k}") for k in ("", "Middle1", "Index1", "Pinky1")])
        dp = _palm([d_at(f"{n}.{s}") for n in ("wrist", "finger3-1", "finger2-1", "finger5-1")])
        for j, b in MIXAMO_TO_MH.items():
            if not b.endswith("." + s):
                continue
            if any(k in b for k in ("clavicle", "upperarm", "lowerarm", "wrist", "finger")):
                out[b] = (dp, sp)
            elif b.startswith("foot"):
                out[b] = (up, up)
            else:
                out[b] = (forward, forward)
    for b in ("spine05", "spine03", "spine01", "neck01", "head"):
        out[b] = (forward, forward)
    return out


def retarget(src, arm, name, frames, hook=None, in_place=True):
    return mocap.retarget(src, arm, frames, name, hook=hook, in_place=in_place, face_forward=False,
                          mapping=MIXAMO_TO_MH, hips_name=M + "Hips", leg=(M + "LeftUpLeg", M + "LeftLeg", M + "LeftFoot"),
                          src_dir_of=mocap._rest_dir, seconds=seconds(src, arm))


def frames_of(src):
    a, b = src.animation_data.action.frame_range
    return list(range(int(a), int(b) + 1))


def aim_pose(arm):
    """The armature-space matrices of the first frame of Mixamo's aiming idle on this body."""
    src = load("idle aiming")
    got = {}

    def grab(world, i):
        got.update({k: v.copy() for k, v in world.items()})
    act = retarget(src, arm, "_aim", [frames_of(src)[0]], hook=grab)
    arm.animation_data.action = None
    bpy.data.actions.remove(act)
    bpy.data.objects.remove(src)
    return got


_grips = {}


def grip(key, arm):
    """The weapon bone's offset from the right wrist: in Mixamo's aiming pose the rifle points straight ahead and
    level, with the wrist where the hand sits on its pistol grip (poses.RIGHT_WRIST). Worked out once per body."""
    if key not in _grips:
        world = aim_pose(arm)
        wrist = world["wrist.R"]
        rifle = Matrix.Translation(wrist.translation - poses.RIGHT_WRIST)
        _grips[key] = wrist.inverted() @ rifle
    return _grips[key].copy()


class LeftHand:
    """Pull the left hand onto the rifle's fore-end, where it is near it already (aiming, carrying)."""

    def __init__(self, rig, reach=0.18):
        self.rig, self.reach = rig, reach

    def __call__(self, world, i):
        r = self.rig
        rifle = world["weapon"]
        rr = rifle.to_3x3()
        target = rifle @ poses.LEFT_WRIST
        if (world["wrist.L"].translation - target).length > self.reach:
            return
        r.two_bone(world, "upperarm01.L", "lowerarm01.L", "wrist.L", target, target + Vector((0.3, 0.1, -1.0)) * 0.4)
        r.place_child(world, "wrist.L")
        r.set_hand(world, "L", (rr @ poses.LEFT_ALONG).normalized(), (rr @ poses.LEFT_PALM).normalized())
        r.curl_fingers(world, "L", 0.8)


class Grip:
    """Close the right hand round the pistol grip (Mixamo's fingers barely bend)."""

    def __init__(self, rig):
        self.rig = rig

    def __call__(self, world, i):
        self.rig.curl_fingers(world, "R", 1.0)


class Drop:
    """The rifle leaves the hands at `release` (a fraction of the clip) and falls flat on the ground beside the body."""

    def __init__(self, rig, n, release=0.25, fall=0.25):
        self.rig, self.n, self.release, self.fall = rig, n, release, fall
        self.start = None

    def __call__(self, world, i):
        t = i / max(1, self.n - 1)
        if t < self.release:
            self.rig.curl_fingers(world, "R", 1.0)
            self.start = world["weapon"].copy()
            return
        if self.start is None:
            self.start = world["weapon"].copy()
        u = min(1.0, (t - self.release) / self.fall)
        s = self.start
        fwd = s.to_3x3() @ Vector((0, -1, 0))
        yaw = math.atan2(fwd.x, -fwd.y)
        # Lying on its left side on the ground, where it fell.
        lying_rot = (Matrix.Rotation(yaw, 3, "Z") @ Matrix.Rotation(math.radians(90), 3, "Y")).to_quaternion()
        end = Vector((s.translation.x, s.translation.y, 0.03))
        pos = s.translation.lerp(end, u * u)
        q = s.to_quaternion().slerp(lying_rot, min(1.0, u * 1.3))
        world["weapon"] = Matrix.LocRotScale(pos, q, Vector((1, 1, 1)))
        self.rig.refresh(world, "weapon")


class Kick:
    """A shot every `period` keys for kneeling fire (Mixamo has none): the shoulders rock back and settle."""

    def __init__(self, rig, period=8):
        self.rig, self.period = rig, period

    def __call__(self, world, i):
        k = math.exp(-(i % self.period) / 1.6)
        m = world["spine01"]
        right = m.to_3x3() @ (self.rig.rest["spine01"].to_3x3().inverted() @ Vector((-1, 0, 0)))
        q = Quaternion(right, math.radians(4.0 * k))
        self.rig.set_rotation(world, "spine01", q.to_matrix() @ m.to_3x3())
        self.rig.refresh(world, "spine01")


def stride(src, arm, frames):
    """How far a loop travels on this body, in metres: the game turns the distance a soldier walks into clip time
    with it, so feet don't slide. Scaled by leg length as the retarget scales the motion."""
    def leg(points):
        return (points[1] - points[0]).length + (points[2] - points[1]).length
    mw = src.matrix_world
    src_leg = leg([mw @ src.data.bones[M + n].head_local for n in ("LeftUpLeg", "LeftLeg", "LeftFoot")])
    dst_leg = leg([arm.data.bones[n].head_local for n in ("upperleg01.L", "lowerleg01.L", "foot.L")])
    scene = bpy.context.scene
    hips = []
    for f in (frames[0], frames[-1]):
        scene.frame_set(f)
        hips.append(mw @ src.pose.bones[M + "Hips"].head)
    d = hips[1] - hips[0]
    return math.hypot(d.x, d.y) * dst_leg / src_leg


def make_all(arm):
    """Every clip in CLIPS on `arm`, whose weapon bone sits where grip() put it."""
    from clips import track
    rig = Rig(arm)
    for name, (file, loops) in CLIPS.items():
        src = load(file)
        frames = frames_of(src)
        n = len(frames)
        hooks = [Grip(rig), LeftHand(rig)]
        if "die" in name:
            hooks = [Drop(rig, n)]
        elif name == "kneel_fire":
            frames = frames[:24]
            hooks = [Kick(rig), Grip(rig), LeftHand(rig)]
        run = lambda world, i, hooks=hooks: [h(world, i) for h in hooks]
        # A loop that goes somewhere carries its stride in its name ("walk@1.234"), for the game to read.
        travel = stride(src, arm, frames) if loops else 0.0
        label = f"{name}@{travel:.3f}" if travel > 0.2 else name
        retarget(src, arm, label, frames, hook=run, in_place=loops)
        track(arm, label)
        bpy.data.objects.remove(src)
