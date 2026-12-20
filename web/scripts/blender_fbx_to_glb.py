#!/usr/bin/env python3
"""
Blender headless FBX → GLB export matching Unity's typical FBX import
(Y-up, -Z forward). Bakes axis conversion into mesh so Three.js Y-up
scenes match TEST_JUAN compositions without extra runtime rotations.
"""
import bpy
import sys
from pathlib import Path


def clear_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for block in bpy.data.meshes:
        bpy.data.meshes.remove(block)
    for block in bpy.data.armatures:
        bpy.data.armatures.remove(block)
    for block in bpy.data.actions:
        bpy.data.actions.remove(block)
    for block in bpy.data.materials:
        bpy.data.materials.remove(block)
    for block in bpy.data.images:
        bpy.data.images.remove(block)


def export_one(src: Path, dst: Path, *, with_anim: bool) -> None:
    clear_scene()
    # Match Unity FBX importer convention for Z-up source files.
    bpy.ops.import_scene.fbx(
        filepath=str(src),
        automatic_bone_orientation=True,
        ignore_leaf_bones=False,
        force_connect_children=False,
        primary_bone_axis="Y",
        secondary_bone_axis="X",
        use_prepost_rot=True,
        axis_forward="-Z",
        axis_up="Y",
    )

    dst.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.gltf(
        filepath=str(dst),
        export_format="GLB",
        export_animations=with_anim,
        export_animation_mode="ACTIVE_ACTIONS" if with_anim else "ACTIONS",
        export_nla_strips=False,
        export_skins=True,
        export_morph=False,
        export_apply=True,  # bake object transforms into mesh
        export_texcoords=True,
        export_normals=True,
        export_materials="EXPORT",
        export_yup=True,
    )
    print(f"OK {src.name} -> {dst} ({dst.stat().st_size} bytes)")


def main(argv):
    # argv after `--`
    if "--" in argv:
        argv = argv[argv.index("--") + 1 :]
    if len(argv) < 2:
        print("Usage: blender -b -P blender_fbx_to_glb.py -- <src.fbx> <dst.glb> [--anim]")
        return 1
    src = Path(argv[0])
    dst = Path(argv[1])
    with_anim = "--anim" in argv
    export_one(src, dst, with_anim=with_anim)
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
