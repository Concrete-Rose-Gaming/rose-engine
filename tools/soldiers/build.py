"""Build every soldier model and animation library for Project 4X-2.

    MH_DATA=.../makehuman/data CMU_DATA=.../cmu-mocap/data python3 tools/soldiers/build.py OUT_DIR [kit ...]

Writes, for each body (man, woman):
  anims_<body>_<gun>.glb      the skeleton and every clip for soldiers carrying that gun
  soldier_<kit>_<body>.glb    the dressed soldier with its rifle, three levels of detail, no clips
Needs Blender as a Python module (pip install bpy) and the MakeHuman and CMU data (tools/soldiers/fetch.sh).
With MIXAMO_DATA pointing at the unzipped Mixamo "Pro Rifle Pack" and "Basic Shooter Pack", the clips come from
those instead of CMU motion capture (see mixamo.py: Mixamo's files may not be handed out, only used).
"""
import os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy
import mh, soldier, clips, mixamo

out = sys.argv[1]
only = set(sys.argv[2:])
os.makedirs(out, exist_ok=True)
clips.CMU = os.environ.get("CMU_DATA", clips.CMU)


def fresh():
    mh.clear_scene()
    bpy.context.scene.render.fps = 30


for body_name in soldier.BODIES:
    guns = sorted({k["gun"] for name, k in soldier.KITS.items() if not only or name in only})
    for gun in guns:
        t = time.time()
        fresh()
        body, arm, v, marks, male = soldier.build_body(body_name)
        bpy.data.objects.remove(body)
        g, spec = soldier.arm_gun(arm, gun)
        bpy.data.objects.remove(g)
        soldier.tiny_mesh(arm)
        if mixamo.available():
            mixamo.make_all(arm)
        else:
            clips.make_all(arm, spec)
        soldier.export(os.path.join(out, f"anims_{body_name}_{gun}.glb"), True)
        print(f"anims {body_name} {gun}: {time.time() - t:.1f}s", flush=True)
    for kit_name, kit in soldier.KITS.items():
        if only and kit_name not in only:
            continue
        t = time.time()
        fresh()
        body, arm, v, marks, male = soldier.build_body(body_name)
        soldier.dress(body, arm, kit, marks, male)
        soldier.eyes(arm, v)
        soldier.arm_gun(arm, kit["gun"])
        soldier.make_lods()
        tris = sum(len(o.data.loop_triangles) if o.data.calc_loop_triangles() is None else 0 for o in bpy.data.objects if o.type == "MESH" and "_lod" not in o.name)
        soldier.export(os.path.join(out, f"soldier_{kit_name.lower()}_{body_name}.glb"), False)
        print(f"{kit_name} {body_name}: {tris} triangles, {time.time() - t:.1f}s", flush=True)
