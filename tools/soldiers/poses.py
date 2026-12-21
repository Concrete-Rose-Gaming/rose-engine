"""How a soldier holds the rifle in each clip, and the kneeling stance: hooks for mocap.retarget."""
import math
from mathutils import Matrix, Quaternion, Vector
from rig import Rig

# Hand placement on a rifle, in the rifle's space (front -Y, up +Z, the shooter's right is -X):
# where the wrist sits and which way the hand and palm point.
RIGHT_WRIST = Vector((-0.035, 0.075, 0.005))
RIGHT_ALONG = Vector((0.25, -0.55, -0.8))   # fingers forward and down round the grip
RIGHT_PALM = Vector((1.0, 0.0, -0.1))       # palm against the grip's right side
LEFT_WRIST = Vector((0.06, -0.24, -0.035))
LEFT_ALONG = Vector((-0.75, -0.55, 0.1))    # fingers forward and across under the fore-end
LEFT_PALM = Vector((-0.35, 0.0, 1.0))       # palm up under it


def rot(pitch=0.0, yaw=0.0, roll=0.0):
    """Muzzle pitch down, yaw towards the shooter's left, roll (cant), in degrees."""
    return (Matrix.Rotation(math.radians(yaw), 3, "Z") @ Matrix.Rotation(math.radians(pitch), 3, "X")
            @ Matrix.Rotation(math.radians(roll), 3, "Y"))


def placements(rig, gun):
    """Where the rifle sits for each hold, in the body's rest space (Blender: the character faces -Y, +Z up),
    worked out from this body's own joints so that tall and short soldiers hold it alike."""
    r = rig.rest
    hip = r["upperleg01.R"].translation
    shoulder = r["upperarm01.R"].translation
    chest = r["spine01"].translation
    # The butt goes in the pocket inside the shoulder joint, raised a little as a shooter shrugs into it.
    pocket = shoulder + Vector((0.055, -0.03, 0.035))
    aim_grip = pocket + Vector((0, -gun["butt"], -gun["bore"]))
    return {
        "carry": (hip + Vector((0.0, -0.24, 0.11)), rot(pitch=28, yaw=32, roll=-15)),   # low ready, across the body
        "port": (chest + Vector((-0.10, -0.21, -0.1)), rot(pitch=-30, yaw=58, roll=-25)),  # running: muzzle up across the chest
        "aim": (aim_grip, rot(pitch=0, yaw=1, roll=-3)),                                  # shouldered
    }


def weapon_local(rig):
    """The weapon bone's offset from the right wrist when the hand grips the rifle."""
    ra, rp = rig.hand_axes("R")
    wrist_rot = rig.turn(ra, rp, RIGHT_ALONG, RIGHT_PALM) @ rig.rest["wrist.R"].to_3x3()
    wrist = Matrix.LocRotScale(RIGHT_WRIST, wrist_rot.to_quaternion(), Vector((1, 1, 1)))
    return wrist.inverted()


class Hold:
    """Arms on a rifle placed relative to the chest, both hands closed on it."""

    def __init__(self, rig, placement, chest="spine01", recoil=None, head_aim=False, gun=None, level=False):
        """level: keep the rifle pointing where the placement says (aiming) instead of turning with the chest."""
        self.rig, self.placement, self.chest, self.recoil, self.head_aim, self.gun = rig, placement, chest, recoil, head_aim, gun
        self.level = level
        self.chest_rest = rig.rest[chest]

    def rifle(self, world, i):
        pos, turn = self.placement
        delta = world[self.chest] @ self.chest_rest.inverted()
        if self.level:
            # Only the position rides on the chest; a steady shooter keeps the muzzle on the target.
            m = Matrix.LocRotScale((delta @ pos.to_4d()).to_3d(), turn.to_quaternion(), Vector((1, 1, 1)))
        else:
            m = delta @ Matrix.LocRotScale(pos, turn.to_quaternion(), Vector((1, 1, 1)))
        if self.recoil:
            kick = self.recoil(i)  # 0..1
            m = m @ Matrix.Translation((0, 0.035 * kick, 0)) @ Matrix.Rotation(math.radians(-5 * kick), 4, "X")
        return m

    def __call__(self, world, i):
        r = self.rig
        rifle = self.rifle(world, i)
        rr = rifle.to_3x3()
        if self.head_aim:
            eye = rifle @ Vector((0, 0.07, (self.gun or {}).get("sight", 0.1) + 0.012))
            self.head_to(world, eye, rr @ Vector((0, -1, 0)))
        for side, wrist, along, palm, pole in (
            ("R", RIGHT_WRIST, RIGHT_ALONG, RIGHT_PALM, Vector((-0.6, 0.3, -0.6))),
            ("L", LEFT_WRIST, LEFT_ALONG, LEFT_PALM, Vector((0.3, 0.1, -1.0))),
        ):
            target = rifle @ wrist
            # The elbow hangs out and down from the hand (poles are in body space: right is -X).
            r.two_bone(world, f"upperarm01.{side}", f"lowerarm01.{side}", f"wrist.{side}", target, target + pole * 0.4)
            r.place_child(world, f"wrist.{side}")
            r.set_hand(world, side, (rr @ along).normalized(), (rr @ palm).normalized())
            r.curl_fingers(world, side, 1.0 if side == "R" else 0.8)

    def head_to(self, world, eye_target, direction):
        """Bend the neck forward and to the side until the right eye is behind the sights, then look along them."""
        r = self.rig
        eye_rest = r.rest["eye.R"].translation if "eye.R" in r.rest else r.rest["head"].translation + Vector((-0.03, -0.09, 0.08))
        head_rest = r.rest["head"]
        saved = {k: world[k].copy() for k in world}
        best = None
        for pitch in range(0, 46, 3):
            for side in range(-15, 16, 5):
                for k in saved:
                    world[k] = saved[k].copy()
                self.bend(world, pitch, side)
                eye = (world["head"] @ head_rest.inverted()) @ eye_rest
                d = (eye - eye_target).length
                if best is None or d < best[0]:
                    best = (d, pitch, side)
        for k in saved:
            world[k] = saved[k].copy()
        self.bend(world, best[1], best[2])
        # Finally turn the head itself to look straight down the barrel, cheek tipped onto the stock.
        m = world["head"]
        fwd = m.to_3x3() @ (r.rest["head"].to_3x3().inverted() @ Vector((0, -1, 0)))
        q = fwd.rotation_difference(direction.normalized())
        q = Quaternion((1, 0, 0, 0)).slerp(q, 0.6)
        tilt = Quaternion(direction.normalized(), math.radians(-10))
        world["head"] = Matrix.LocRotScale(m.translation, ((tilt @ q).to_matrix() @ m.to_3x3()).to_quaternion(), Vector((1, 1, 1)))
        r.refresh(world, "head")

    def bend(self, world, pitch, side):
        """Pitch the neck forward (degrees, shared over the neck bones) and lean it towards the right shoulder."""
        r = self.rig
        for name in ("neck01", "neck02", "neck03"):
            if name not in world:
                continue
            m = world[name]
            right = m.to_3x3() @ (r.rest[name].to_3x3().inverted() @ Vector((-1, 0, 0)))
            fwd = m.to_3x3() @ (r.rest[name].to_3x3().inverted() @ Vector((0, -1, 0)))
            q = Quaternion(right, math.radians(-pitch / 3)) @ Quaternion(fwd, math.radians(side / 3))
            r.set_rotation(world, name, q.to_matrix() @ m.to_3x3())
            r.refresh(world, name)


def shift(rig, world, name, offset):
    """Move a bone and everything below it, keeping all their rotations."""
    world[name] = Matrix.Translation(offset) @ world[name]
    for c in rig.children[name]:
        shift(rig, world, c, offset)


class Kneel:
    """Down on the right knee, left foot forward: hips lowered, legs by IK, the upper body as captured."""

    def __init__(self, rig):
        self.rig = rig
        r = rig.rest
        self.thigh = (r["lowerleg01.L"].translation - r["upperleg01.L"].translation).length
        self.shin = (r["foot.L"].translation - r["lowerleg01.L"].translation).length

    def __call__(self, world, i):
        r = self.rig
        root = world["root"].translation
        hip_z = 0.07 + self.thigh * 0.93
        shift(r, world, "root", Vector((0, 0.02, hip_z - root.z + 0.06)))
        # Right: knee on the ground under the hip, shin lying back along the ground, toes down.
        hip = world["upperleg01.R"].translation
        knee = Vector((hip.x - 0.02, hip.y - 0.06, 0.07))
        ankle = knee + Vector((0.0, self.shin * 0.97, 0.07))
        r.two_bone(world, "upperleg01.R", "lowerleg01.R", "foot.R", ankle, knee + Vector((0, -0.3, -0.05)))
        r.place_child(world, "foot.R")
        self.foot(world, "R", Vector((0, 0.45, -0.85)))
        # Left: foot planted ahead, knee up.
        hip = world["upperleg01.L"].translation
        ankle = Vector((hip.x + 0.06, hip.y - 0.42, 0.085))
        r.two_bone(world, "upperleg01.L", "lowerleg01.L", "foot.L", ankle, ankle + Vector((0.05, -0.2, 0.6)))
        r.place_child(world, "foot.L")
        self.foot(world, "L", Vector((0.1, -1, -0.05)))

    def foot(self, world, side, along):
        r = self.rig
        name = f"foot.{side}"
        rest = r.rest[name].to_3x3()
        ra = rest @ Vector((0, 1, 0))
        q = ra.rotation_difference(along.normalized())
        r.set_rotation(world, name, q.to_matrix() @ rest)
        r.refresh(world, name)


def chain(*hooks):
    def run(world, i):
        for h in hooks:
            h(world, i)
    return run
