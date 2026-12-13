"""Blender headless script: import VRChat outfit FBX, bind matched textures, export lightweight .glb."""
import bpy
import json
import os
import sys

argv = sys.argv
argv = argv[argv.index("--") + 1:]
CFG = json.load(open(argv[0], encoding="utf-8"))


def load_resized_image(path, max_dim=1024, colorspace="sRGB"):
    img = bpy.data.images.load(path, check_existing=True)
    img.colorspace_settings.name = colorspace
    w, h = img.size[0], img.size[1]
    if w > max_dim or h > max_dim:
        scale = max_dim / max(w, h)
        img.scale(max(64, int(round(w * scale))), max(64, int(round(h * scale))))
    img.pack()
    return img


def setup_material(mat, base_path, normal_path=None, color=None, double_sided=True):
    mat.use_nodes = True
    mat.use_backface_culling = not double_sided
    tree = mat.node_tree
    tree.nodes.clear()

    out = tree.nodes.new("ShaderNodeOutputMaterial")
    bsdf = tree.nodes.new("ShaderNodeBsdfPrincipled")
    rgba = tuple(color) if (color and len(color) == 4) else (1.0, 1.0, 1.0, 1.0)
    bsdf.inputs["Base Color"].default_value = rgba
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["Roughness"].default_value = 0.90
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.18
    tree.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    if base_path and os.path.exists(base_path):
        tex = tree.nodes.new("ShaderNodeTexImage")
        tex.image = load_resized_image(base_path, int(CFG.get("max_tex", 1024)), "sRGB")
        # If _Color tint is non-white, multiply texture by _Color
        if rgba[0] < 0.98 or rgba[1] < 0.98 or rgba[2] < 0.98:
            mix = tree.nodes.new("ShaderNodeMix")
            mix.data_type = "RGBA"
            mix.blend_type = "MULTIPLY"
            mix.inputs["Factor"].default_value = 1.0
            mix.inputs["B"].default_value = rgba
            tree.links.new(tex.outputs["Color"], mix.inputs["A"])
            tree.links.new(mix.outputs["Result"], bsdf.inputs["Base Color"])
        else:
            tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])

    if normal_path and os.path.exists(normal_path):
        ntex = tree.nodes.new("ShaderNodeTexImage")
        ntex.image = load_resized_image(normal_path, int(CFG.get("max_tex", 1024)), "Non-Color")
        nmap = tree.nodes.new("ShaderNodeNormalMap")
        nmap.inputs["Strength"].default_value = 0.65
        tree.links.new(ntex.outputs["Color"], nmap.inputs["Color"])
        tree.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])


bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(
    filepath=CFG["fbx"],
    automatic_bone_orientation=False,
    ignore_leaf_bones=False,
    use_anim=False,
)

remove_meshes = set(CFG.get("remove_meshes", []))
for ob in list(bpy.data.objects):
    if ob.type == "MESH" and ob.name in remove_meshes:
        bpy.data.objects.remove(ob, do_unlink=True)
    elif ob.type in ("CAMERA", "LIGHT"):
        bpy.data.objects.remove(ob, do_unlink=True)

mat_map = CFG.get("materials", {})
mesh_mat_slots = CFG.get("mesh_materials", {})

def find_fuzzy_spec(name):
    import re
    clean = re.sub(r"\.\d{3}$", "", name or "").strip().lower()
    if clean in mat_map:
        return mat_map[clean]
    tokens = [t for t in re.split(r"[^a-z0-9\u3040-\u9fff]+", clean) if len(t) >= 2 and t not in ("mat", "material", "milltina", "miltina", "default", "cloth")]
    if tokens:
        best_score, best_spec = 0, None
        for k, spec in mat_map.items():
            if k == "*":
                continue
            kl = k.lower()
            score = sum(1 for t in tokens if t in kl)
            if score > best_score:
                best_score, best_spec = score, spec
        if best_spec and best_score > 0:
            return best_spec
    return mat_map.get("*")

# 1. Apply exact Unity Prefab SkinnedMeshRenderer material slot overrides first!
configured_mats = set()
for ob in bpy.data.objects:
    if ob.type != "MESH" or not ob.data.materials:
        continue
    slots = mesh_mat_slots.get(ob.name) or mesh_mat_slots.get(ob.name.lower())
    if not slots:
        continue
    for idx, mat in enumerate(ob.data.materials):
        if mat is None or idx >= len(slots) or not slots[idx]:
            continue
        spec = slots[idx]
        # Clone material if already configured differently on another mesh
        if mat.name in configured_mats:
            mat = mat.copy()
            ob.data.materials[idx] = mat
        setup_material(mat, spec.get("base"), spec.get("normal"), spec.get("color"), double_sided=spec.get("double_sided", True))
        configured_mats.add(mat.name)

# 2. Apply material-name / fuzzy-token / fallback mapping for any remaining materials
for mat in bpy.data.materials:
    if mat.name in configured_mats:
        continue
    spec = mat_map.get(mat.name) or mat_map.get(mat.name.lower()) or find_fuzzy_spec(mat.name)
    if spec:
        setup_material(mat, spec.get("base"), spec.get("normal"), spec.get("color"), double_sided=spec.get("double_sided", True))
        configured_mats.add(mat.name)

for ob in bpy.data.objects:
    if ob.type == "MESH":
        if ob.data.shape_keys:
            for kb in ob.data.shape_keys.key_blocks:
                kb.value = 0.0
        # Strip unused vertex color attributes to cut GLB file size & memory by up to 40%
        if hasattr(ob.data, "color_attributes"):
            for ca in list(ob.data.color_attributes):
                ob.data.color_attributes.remove(ca)

out_glb = CFG["out"]
os.makedirs(os.path.dirname(out_glb), exist_ok=True)
bpy.ops.export_scene.gltf(
    filepath=out_glb,
    export_format="GLB",
    export_yup=True,
    export_skins=True,
    export_morph=True,
    export_morph_normal=False,
    export_materials="EXPORT",
    export_image_format="WEBP",
    export_image_quality=85,
    export_animations=False,
)
print(f"[vrc_outfit_pipeline] exported {out_glb} ({os.path.getsize(out_glb)} bytes)", flush=True)
