"""Every clip a soldier needs, made on one armature: motion capture for the legs and body, the rifle held by IK,
and a death built from key poses. Each clip becomes an NLA track, which the glTF exporter turns into an animation."""
import math, os
import bpy
from mathutils import Matrix, Quaternion, Vector
import mocap, poses
from rig import Rig

CMU = os.path.join(os.path.dirname(os.path.abspath(__file__)), ".cache", "cmu-mocap", "data")


def keep_bone(name):
    """The game skeleton: body, arms, fingers, legs. Face, toes, metacarpals, breasts and eyes merge into parents."""
    drop = ("toe", "metacarpal", "breast", "eye", "jaw", "tongue", "special", "oris", "levator", "temporalis",
            "risorius", "orbicularis", "oculi", "mandible", "cheek", "nose", "brow", "lip", "ear")
    return not any(name.startswith(d) or ("." in name and name.split(".")[0].startswith(d)) for d in drop)


def track(arm, name):
    t = arm.animation_data.nla_tracks.new()
    t.name = name
    t.strips.new(name, 1, arm.animation_data.action)
    arm.animation_data.action = None


def mocap_clip(arm, name, bvh, frames, hook, **kw):
    src = mocap.import_bvh(bvh)
    mocap.retarget(src, arm, frames, name, hook=hook, **kw)
    track(arm, name)
    bpy.data.objects.remove(src)


def cycle(bvh, first, last, min_len, max_len):
    src = mocap.import_bvh(bvh)
    a, b, _ = mocap.find_cycle(src, first, last, min_len, max_len, step=2)
    bpy.data.objects.remove(src)
    return a, b


def every(a, b, step=4):
    """120 fps capture to 30 fps keys, both ends included so a loop closes."""
    return list(range(a, b + 1, step))


def recoil(period_frames):
    """A shot at the start of each period: a sharp kick that settles over a few frames."""
    return lambda i: math.exp(-(i % period_frames) / 1.6)


class Keyed:
    """Blend between key poses (armature-space matrices) by local rotations, so bones never stretch."""

    def __init__(self, rig, keys, times, n):
        self.rig, self.keys, self.times, self.n = rig, keys, times, n
        self.order = []

        def visit(b):
            self.order.append(b.name)
            for c in b.children:
                visit(c)
        for b in rig.bones:
            if b.parent is None:
                visit(b)

    def local(self, world):
        out = {}
        for name in self.order:
            p = self.rig.bones[name].parent
            out[name] = (world[p.name].inverted() @ world[name]) if p else world[name].copy()
        return out

    def __call__(self, world, i):
        t = i / max(1, self.n - 1)
        k = 0
        while k + 1 < len(self.times) - 1 and t > self.times[k + 1]:
            k += 1
        span = self.times[k + 1] - self.times[k]
        u = min(1.0, max(0.0, (t - self.times[k]) / span)) if span > 0 else 1.0
        u = u * u * (3 - 2 * u)  # ease in and out
        a, b = self.local(self.keys[k]), self.local(self.keys[k + 1])
        for name in self.order:
            p = self.rig.bones[name].parent
            la, lb = a[name], b[name]
            q = la.to_quaternion().slerp(lb.to_quaternion(), u)
            pos = la.translation.lerp(lb.translation, u)
            m = Matrix.LocRotScale(pos, q, Vector((1, 1, 1)))
            world[name] = (world[p.name] @ m) if p else m


def snapshot(arm, bvh, frame, hook):
    """The armature-space matrices of one captured frame with a hook applied, as a key pose."""
    src = mocap.import_bvh(bvh)
    got = {}

    def grab(world, i):
        hook(world, i)
        got.update({k: v.copy() for k, v in world.items()})
    act = mocap.retarget(src, arm, [frame], "_snap", hook=grab)
    arm.animation_data.action = None
    bpy.data.actions.remove(act)
    bpy.data.objects.remove(src)
    return got


def prone_pose(rig, gun):
    """Face down on the ground, head turned, arms loose; the rifle lying beside the right hand."""
    r = rig.rest
    world = {}
    # The whole body tipped forward 90 degrees about the feet, then lowered to lie on the ground.
    # Rotating +88 degrees about x takes up (+Z) to forward (-Y) and the front of the body to the ground.
    tip = Matrix.Translation((0, 0.12, 0.13)) @ Matrix.Rotation(math.radians(88), 4, "X")
    for name in Keyed(rig, [], [], 1).order:
        world[name] = tip @ r[name]
    # Head turned to the side, arms spread a little.
    head = world["head"]
    world["head"] = Matrix.LocRotScale(head.translation, (Quaternion(head.to_3x3() @ Vector((0, 1, 0)), math.radians(70)).to_matrix() @ head.to_3x3()).to_quaternion(), Vector((1, 1, 1)))
    rig.refresh(world, "head")
    for side, s in (("L", 1), ("R", -1)):
        up = f"upperarm01.{side}"
        m = world[up]
        q = Quaternion(Vector((0, 1, 0)), math.radians(25 * s))
        world[up] = Matrix.LocRotScale(m.translation, (q.to_matrix() @ m.to_3x3()).to_quaternion(), Vector((1, 1, 1)))
        rig.refresh(world, up)
    # The rifle on the ground to the right, lying on its side.
    hand = world["wrist.R"].translation
    world["weapon"] = Matrix.LocRotScale(Vector((hand.x - 0.25, hand.y + 0.1, 0.03)), (Matrix.Rotation(math.radians(80), 3, "Y") @ Matrix.Rotation(math.radians(30), 3, "Z")).to_quaternion(), Vector((1, 1, 1)))
    return world


def knees_pose(rig, base):
    """Collapsed onto both knees, slumped forward, arms dropping."""
    world = {k: v.copy() for k, v in base.items()}
    kneel = poses.Kneel(rig)
    thigh, shin = kneel.thigh, kneel.shin
    poses.shift(rig, world, "root", Vector((0, 0.05, (0.08 + thigh * 0.9) - world["root"].translation.z)))
    for side, x in (("R", -1), ("L", 1)):
        hip = world[f"upperleg01.{side}"].translation
        knee = Vector((hip.x + 0.03 * x, hip.y - 0.12, 0.07))
        ankle = knee + Vector((0, shin * 0.97, 0.05))
        rig.two_bone(world, f"upperleg01.{side}", f"lowerleg01.{side}", f"foot.{side}", ankle, knee + Vector((0, -0.3, 0)))
        rig.place_child(world, f"foot.{side}")
    # Slump: bend the spine forward.
    for name, deg in (("spine05", 10), ("spine03", 14), ("spine01", 12), ("neck01", 20)):
        m = world[name]
        q = Quaternion(Vector((1, 0, 0)), math.radians(deg))  # +x tips the top forward (-Y)
        world[name] = Matrix.LocRotScale(m.translation, (q.to_matrix() @ m.to_3x3()).to_quaternion(), Vector((1, 1, 1)))
        rig.refresh(world, name)
    return world


def make_all(arm, gun, kind="soldier"):
    """All clips on `arm` for a soldier carrying `gun` (a weapons spec)."""
    rig = Rig(arm)
    place = poses.placements(rig, gun)
    carry = poses.Hold(rig, place["carry"])
    port = poses.Hold(rig, place["port"])
    aim = poses.Hold(rig, place["aim"], head_aim=True, gun=gun, level=True)
    fire = poses.Hold(rig, place["aim"], head_aim=True, gun=gun, level=True, recoil=recoil(8))
    kneel = poses.Kneel(rig)
    stand = f"{CMU}/077/77_02.bvh"

    a, b = cycle(f"{CMU}/007/07_01.bvh", 30, 300, 100, 150)
    mocap_clip(arm, "walk", f"{CMU}/007/07_01.bvh", every(a, b), carry)
    a, b = cycle(f"{CMU}/009/09_01.bvh", 20, 140, 60, 110)
    mocap_clip(arm, "run", f"{CMU}/009/09_01.bvh", every(a, b), port)
    a, b = cycle(f"{CMU}/136/136_09.bvh", 200, 900, 110, 200)
    mocap_clip(arm, "crouch", f"{CMU}/136/136_09.bvh", every(a, b), carry)
    a, b = cycle(stand, 100, 900, 220, 360)
    mocap_clip(arm, "idle", stand, every(a, b), carry)
    mocap_clip(arm, "aim", stand, every(a, b), aim)
    mocap_clip(arm, "fire", stand, every(a, a + 60), fire)          # 0.5 s: two shots a second
    mocap_clip(arm, "kneel", stand, every(a, b), poses.chain(kneel, aim))
    mocap_clip(arm, "kneel_fire", stand, every(a, a + 60), poses.chain(kneel, fire))

    # Death: hit, knees give, face down. Keys from a standing frame.
    start = snapshot(arm, stand, a, carry)
    knees = knees_pose(rig, start)
    lying = prone_pose(rig, gun)
    n = 40  # 1.3 s
    mocap_clip(arm, "die", stand, [a] * n, Keyed(rig, [start, knees, lying], [0.0, 0.45, 1.0], n), in_place=True)
