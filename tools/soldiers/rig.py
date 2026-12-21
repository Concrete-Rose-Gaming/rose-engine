"""Posing helpers that work on a frame's armature-space bone matrices (the dict mocap.retarget hands to hooks):
recompute a branch after changing a bone, two-bone IK for arms and legs, hands set by direction, fingers curled
round a grip, and the rifle that the right hand holds.
"""
import math
import bpy
from mathutils import Matrix, Quaternion, Vector


class Rig:
    def __init__(self, arm):
        self.arm = arm
        self.bones = arm.data.bones
        self.rest = {b.name: b.matrix_local.copy() for b in self.bones}
        self.local = {b.name: (b.parent.matrix_local.inverted() @ b.matrix_local) if b.parent else b.matrix_local.copy() for b in self.bones}
        self.children = {b.name: [c.name for c in b.children] for b in self.bones}

    # ---- matrices

    def refresh(self, world, name, skip=()):
        """Recompute the descendants of `name` from their rest offsets (after `name` itself changed)."""
        for c in self.children[name]:
            if c in skip:
                continue
            world[c] = world[name] @ self.local[c]
            self.refresh(world, c, skip)

    def head(self, world, name):
        return world[name].translation.copy()

    def set_rotation(self, world, name, rot3):
        m = Matrix.LocRotScale(world[name].translation, rot3.to_quaternion(), Vector((1, 1, 1)))
        world[name] = m

    def place_child(self, world, name):
        """Put a bone back where its parent's rest offset says, keeping its rotation."""
        parent = self.bones[name].parent.name
        pos = (world[parent] @ self.local[name]).translation
        world[name] = Matrix.LocRotScale(pos, world[name].to_quaternion(), Vector((1, 1, 1)))

    # ---- direction frames

    @staticmethod
    def frame(a, b):
        """An orthonormal frame from a main direction a and a second direction b."""
        x = a.normalized()
        z = x.cross(b)
        if z.length < 1e-6:
            z = x.cross(Vector((0, 0, 1)) if abs(x.z) < 0.9 else Vector((1, 0, 0)))
        z.normalize()
        y = z.cross(x)
        return Matrix((x, y, z)).transposed()

    def turn(self, rest_a, rest_b, a, b):
        """The rotation taking directions (rest_a, rest_b) to (a, b)."""
        return self.frame(a, b) @ self.frame(rest_a, rest_b).inverted()

    # ---- IK

    def two_bone(self, world, upper, lower, end, target, pole, upper_twist=None, lower_twist=None):
        """Bend upper and lower so the head of `end` reaches `target`, the middle joint towards `pole` (a point).
        Twist bones between keep their rest offsets. Lengths come from the rest pose."""
        r = self.rest
        s = world[upper].translation.copy()
        l1 = (r[lower].translation - r[upper].translation).length
        l2 = (r[end].translation - r[lower].translation).length
        d = target - s
        dist = max(1e-4, min(d.length, (l1 + l2) * 0.999))
        dn = d.normalized()
        cos_a = max(-1.0, min(1.0, (l1 * l1 + dist * dist - l2 * l2) / (2 * l1 * dist)))
        side = (pole - s) - dn * (pole - s).dot(dn)
        if side.length < 1e-6:
            side = Vector((0, 0, -1)) - dn * (-dn.z)
        side.normalize()
        elbow = s + dn * (l1 * cos_a) + side * (l1 * math.sqrt(max(0.0, 1 - cos_a * cos_a)))
        wrist = s + dn * dist
        # Rest directions and bend plane of each bone.
        r_up = (r[lower].translation - r[upper].translation)
        r_lo = (r[end].translation - r[lower].translation)
        r_n = r_up.cross(r_lo)
        if r_n.length < 1e-6:
            r_n = r[upper].to_3x3() @ Vector((0, 0, 1))
        n = (elbow - s).cross(wrist - elbow)
        if n.length < 1e-6:
            n = side.cross(dn)
        rot_up = self.turn(r_up, r_n, elbow - s, n) @ r[upper].to_3x3()
        self.set_rotation(world, upper, rot_up)
        self.refresh(world, upper)
        if upper_twist:
            pass  # follows upper at its rest offset
        world[lower] = Matrix.LocRotScale(world[lower].translation, (self.turn(r_lo, r_n, wrist - elbow, n) @ r[lower].to_3x3()).to_quaternion(), Vector((1, 1, 1)))
        self.refresh(world, lower)
        return elbow, wrist

    # ---- hands

    def hand_axes(self, side):
        """Rest directions of a hand: along it (wrist to middle knuckle) and out of the palm."""
        r = self.rest
        w = r[f"wrist.{side}"].translation
        mid = r[f"finger3-1.{side}"].translation
        idx = r[f"finger2-1.{side}"].translation
        pinky = r[f"finger5-1.{side}"].translation
        along = (mid - w).normalized()
        across = (pinky - idx).normalized()
        palm = along.cross(across).normalized()
        # The palm faces the thigh at rest: towards the body's middle.
        if palm.x * (1 if w.x < 0 else -1) < 0:
            palm = -palm
        return along, palm

    def set_hand(self, world, side, along, palm):
        """Turn the wrist so the hand points `along`, its palm facing `palm`; half the twist goes to the forearm."""
        name = f"wrist.{side}"
        ra, rp = self.hand_axes(side)
        rot = self.turn(ra, rp, along, palm) @ self.rest[name].to_3x3()
        # Share the twist about the forearm with lowerarm02, so the wrist doesn't wring like a sweet wrapper.
        fore = f"lowerarm02.{side}"
        if fore in world:
            parent_rot = world[fore].to_3x3()
            rel = (parent_rot.inverted() @ rot) @ (self.local[name].to_3x3().inverted())
            q = rel.to_quaternion()
            axis = (self.rest[fore].to_3x3().inverted() @ (self.rest[name].translation - self.rest[fore].translation)).normalized()
            # swing-twist split about the forearm's own axis
            twist = Quaternion((q.w, *(axis * Vector((q.x, q.y, q.z)).dot(axis)))).normalized()
            half = Quaternion((1, 0, 0, 0)).slerp(twist, 0.5)
            world[fore] = Matrix.LocRotScale(world[fore].translation, (parent_rot @ half.to_matrix()).to_quaternion(), Vector((1, 1, 1)))
            self.place_child(world, name)
        self.set_rotation(world, name, rot)
        self.refresh(world, name)

    def curl_fingers(self, world, side, amount=1.0, thumb=0.5):
        """Close the hand as round a grip: about 55, 70 and 45 degrees per finger joint at amount 1."""
        along, palm = None, None
        wrist = world[f"wrist.{side}"]
        r = self.rest
        across_rest = (r[f"finger5-1.{side}"].translation - r[f"finger2-1.{side}"].translation)
        rest_rot = r[f"wrist.{side}"].to_3x3()
        across = (wrist.to_3x3() @ rest_rot.inverted() @ across_rest).normalized()
        ra, rp = self.hand_axes(side)
        palm = (wrist.to_3x3() @ rest_rot.inverted() @ rp).normalized()
        for f in range(2, 6):
            for j, angle in ((1, 55), (2, 70), (3, 45)):
                name = f"finger{f}-{j}.{side}"
                if name not in world:
                    continue
                self.place_child(world, name)
                m = world[name]
                # Curl towards the palm: pick the sign that brings the finger's tip palm-side.
                d = (m.to_3x3() @ Vector((0, 1, 0)))
                axis = across if d.cross(across).dot(palm) < 0 else -across
                q = Quaternion(axis, math.radians(angle * amount))
                world[name] = Matrix.LocRotScale(m.translation, (q.to_matrix() @ m.to_3x3()).to_quaternion(), Vector((1, 1, 1)))
                self.refresh(world, name)
        for j, angle in ((1, 25), (2, 25), (3, 20)):
            name = f"finger1-{j}.{side}"
            if name not in world:
                continue
            self.place_child(world, name)
            m = world[name]
            d = m.to_3x3() @ Vector((0, 1, 0))
            axis = d.cross(palm).normalized()
            q = Quaternion(axis, math.radians(angle * thumb))
            world[name] = Matrix.LocRotScale(m.translation, (q.to_matrix() @ m.to_3x3()).to_quaternion(), Vector((1, 1, 1)))
            self.refresh(world, name)


def add_weapon_bone(arm, parent="wrist.R", name="weapon"):
    """A bone the rifle is skinned to, child of the right wrist."""
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm.data.edit_bones.new(name)
    p = arm.data.edit_bones[parent]
    eb.head = p.head
    eb.tail = p.head + Vector((0, -0.1, 0))
    eb.parent = p
    bpy.ops.object.mode_set(mode="OBJECT")
