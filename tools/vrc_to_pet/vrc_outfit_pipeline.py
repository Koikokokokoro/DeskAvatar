r"""VRChat Outfit (.unitypackage / .fbx) -> DeskAvatar Lightweight .glb Pipeline.

Usage:
  # 1. Scan a clothes folder to see all outfits & Normal/FC body support:
  python vrc_outfit_pipeline.py --scan "E:\models\Milltina(ミルティナ)_ver1.01.1\clothes"

  # 2. Convert a single outfit folder to a ready-to-wear .glb in vrm/outfits/<avatar>/:
  python vrc_outfit_pipeline.py --input "E:\models\Milltina(ミルティナ)_ver1.01.1\clothes\Cross_maid" --avatar Milltina

  # 3. Convert FlatChest (FC) variant if available:
  python vrc_outfit_pipeline.py --input "...\clothes\steelsnowflake" --avatar Milltina --fc
"""
import argparse
import json
import os
import re
import shutil
import subprocess
import tarfile
import tempfile

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
BLENDER_HELPER = os.path.join(SCRIPT_DIR, "blender_export_outfit.py")
DEFAULT_BLENDER = r"D:\Steam\steamapps\common\Blender\blender.exe"
DEFAULT_OUTFITS_ROOT = os.path.abspath(os.path.join(SCRIPT_DIR, "..", "..", "vrm", "outfits"))

IMG_EXTS = (".png", ".jpg", ".jpeg", ".tga")


def is_fc_name(name: str) -> bool:
    s = name.lower()
    tokens = re.split(r"[^a-z0-9]+", s)
    return (
        "fc" in tokens
        or "flat" in s
        or "flatchest" in s
        or "_small" in s
        or "小胸" in name
        or "ちっぱい" in name
    )


def extract_outfit_sources(input_dir: str, work_dir: str):
    """Extract .fbx, images, .mat, and .prefab files from all .unitypackage files + loose files."""
    fbx_list = []
    guid_to_path = {}
    mat_files = []     # (path, orig_name, guid_or_none)
    prefab_files = []  # (path, orig_name)
    all_images = []

    os.makedirs(work_dir, exist_ok=True)

    for root, _, files in os.walk(input_dir):
        for fn in files:
            full = os.path.join(root, fn)
            low = fn.lower()
            if low.endswith(".unitypackage"):
                try:
                    with tarfile.open(full, "r:gz") as tf:
                        by_guid = {}
                        for m in tf.getmembers():
                            parts = m.name.replace("\\", "/").split("/")
                            if len(parts) == 2 and parts[1] in ("pathname", "asset"):
                                by_guid.setdefault(parts[0], {})[parts[1]] = m
                        for guid, d in by_guid.items():
                            if "pathname" not in d or "asset" not in d:
                                continue
                            rel = tf.extractfile(d["pathname"]).read().decode("utf-8", errors="ignore").splitlines()[0].strip()
                            rl = rel.lower()
                            if not (rl.endswith(".fbx") or rl.endswith(".mat") or rl.endswith(".prefab") or rl.endswith(IMG_EXTS)):
                                continue
                            safe_name = f"{guid[:8]}_{os.path.basename(rel)}"
                            dst = os.path.join(work_dir, safe_name)
                            with open(dst, "wb") as out_f:
                                out_f.write(tf.extractfile(d["asset"]).read())
                            guid_to_path[guid] = (dst, os.path.basename(rel))
                            if rl.endswith(".fbx"):
                                fbx_list.append((dst, os.path.basename(rel)))
                            elif rl.endswith(".mat"):
                                mat_files.append((dst, os.path.basename(rel), guid))
                            elif rl.endswith(".prefab"):
                                prefab_files.append((dst, os.path.basename(rel)))
                            elif rl.endswith(IMG_EXTS):
                                all_images.append((dst, os.path.basename(rel)))
                except Exception as exc:
                    print(f"[warn] failed reading {fn}: {exc}")
            elif low.endswith(".fbx"):
                fbx_list.append((full, fn))
            elif low.endswith(IMG_EXTS):
                all_images.append((full, fn))
            elif low.endswith(".mat"):
                mat_files.append((full, fn, None))
            elif low.endswith(".prefab"):
                prefab_files.append((full, fn))

    return fbx_list, guid_to_path, mat_files, prefab_files, all_images


def parse_unity_mat_textures(mat_files, guid_to_path):
    """Parse Unity YAML .mat files -> (mat_map_by_name, mat_map_by_guid)."""
    mat_map = {}
    mat_by_guid = {}
    tex_block_re = re.compile(
        r"-\s+(_MainTex|_BaseMap|_BumpMap|_NormalMap):\s*\r?\n\s*m_Texture:\s*\{[^}]*guid:\s*([0-9a-f]{32})",
        re.IGNORECASE,
    )
    color_re = re.compile(
        r"-\s+(_Color|_BaseColor):\s*\{r:\s*([0-9.eE+-]+),\s*g:\s*([0-9.eE+-]+),\s*b:\s*([0-9.eE+-]+),\s*a:\s*([0-9.eE+-]+)\}",
        re.IGNORECASE,
    )
    name_re = re.compile(r"^\s*m_Name:\s*(.+)$", re.MULTILINE)

    for mat_path, orig_name, mat_guid in mat_files:
        try:
            txt = open(mat_path, "r", encoding="utf-8", errors="ignore").read()
        except Exception:
            continue
        m_name = name_re.search(txt)
        mat_name = m_name.group(1).strip() if m_name else os.path.splitext(orig_name)[0]
        base_img, norm_img = None, None
        for prop, guid in tex_block_re.findall(txt):
            hit = guid_to_path.get(guid)
            if not hit:
                continue
            if prop.lower() in ("_maintex", "_basemap") and not base_img:
                base_img = hit[0]
            elif prop.lower() in ("_bumpmap", "_normalmap") and not norm_img:
                norm_img = hit[0]
        color = None
        mc = color_re.search(txt)
        if mc:
            try:
                color = [float(mc.group(i)) for i in range(2, 6)]
            except Exception:
                color = None
        if base_img or norm_img or color:
            spec = {"base": base_img, "normal": norm_img, "color": color, "double_sided": True}
            mat_map[mat_name] = spec
            mat_map[mat_name.lower()] = spec
            if mat_guid:
                mat_by_guid[mat_guid] = spec
    return mat_map, mat_by_guid


def parse_prefab_mesh_materials(prefab_files, mat_by_guid, prefer_fc=False):
    """Parse Unity .prefab YAML -> (mesh_mats, inactive_mesh_names)."""
    if not prefab_files:
        return {}, []
    fc_p = [x for x in prefab_files if is_fc_name(x[1])]
    norm_p = [x for x in prefab_files if not is_fc_name(x[1])]
    pool = (fc_p if prefer_fc and fc_p else norm_p) or prefab_files
    pool.sort(key=lambda x: os.path.getsize(x[0]) if os.path.exists(x[0]) else 0, reverse=True)

    mesh_mats = {}
    inactive_names = set()
    for pref_path, _ in pool[:3]:
        try:
            txt = open(pref_path, "r", encoding="utf-8", errors="ignore").read()
        except Exception:
            continue
        go_names = {}
        blocks = txt.split("--- !u!")
        for blk in blocks[1:]:
            hdr = blk.splitlines()[0]
            m_id = re.search(r"&(\d+)", hdr)
            if not m_id:
                continue
            fid = m_id.group(1)
            if blk.startswith("1 "):
                mn = re.search(r"^\s*m_Name:\s*(.+)$", blk, re.MULTILINE)
                if mn:
                    gname = mn.group(1).strip()
                    go_names[fid] = gname
                    if re.search(r"^\s*m_IsActive:\s*0\b", blk, re.MULTILINE):
                        inactive_names.add(gname)

        for blk in blocks[1:]:
            if not (blk.startswith("137 ") or blk.startswith("23 ")):
                continue
            mg = re.search(r"m_GameObject:\s*\{fileID:\s*(\d+)\}", blk)
            if not mg:
                continue
            gname = go_names.get(mg.group(1))
            if not gname:
                continue
            if re.search(r"^\s*m_Enabled:\s*0\b", blk, re.MULTILINE):
                inactive_names.add(gname)
            mm = re.search(r"m_Materials:\s*\r?\n((?:\s*-\s*\{[^}]+\}\r?\n?)+)", blk)
            if not mm:
                continue
            guids = re.findall(r"guid:\s*([0-9a-f]{32})", mm.group(1), re.IGNORECASE)
            specs = [mat_by_guid.get(g) for g in guids]
            if any(specs) and gname not in mesh_mats:
                mesh_mats[gname] = specs
                mesh_mats[gname.lower()] = specs
        if mesh_mats or inactive_names:
            break
    return mesh_mats, sorted(inactive_names)


def pick_fallback_textures(all_images):
    """Fallback when a material has no matching Unity .mat GUID."""
    base_candidates = []
    norm_candidates = []
    for path, orig in all_images:
        ol = orig.lower()
        if any(k in ol for k in ("normal", "_nm", " nm.", "bump")):
            norm_candidates.append((path, orig))
        elif any(k in ol for k in ("mask", "opacity", "alpha", "rough", "metal", "ao", "matcap")):
            continue
        else:
            base_candidates.append((path, orig))
    return (
        base_candidates[0][0] if base_candidates else None,
        norm_candidates[0][0] if norm_candidates else None,
    )


def pick_best_fbx(fbx_list, prefer_fc: bool, explicit_fbx: str = ""):
    if not fbx_list:
        return None
    if explicit_fbx:
        q = explicit_fbx.lower()
        for path, orig in fbx_list:
            if q in orig.lower():
                return (path, orig)
    # Deduplicate by orig name, prefer non-prop (avatar/milltina) FBXs
    fc_cands = [x for x in fbx_list if is_fc_name(x[1])]
    norm_cands = [x for x in fbx_list if not is_fc_name(x[1])]
    pool = (fc_cands if prefer_fc and fc_cands else norm_cands) or fbx_list
    # Prefer largest FBX (main outfit vs small prop like bag/book)
    pool.sort(key=lambda x: os.path.getsize(x[0]) if os.path.exists(x[0]) else 0, reverse=True)
    return pool[0]


def scan_clothes_dir(clothes_dir: str):
    print(f"Scanning: {clothes_dir}\n")
    print(f"{'Outfit Folder':34s} | {'Normal':6s} | {'FC/Small':8s} | Packages")
    print("-" * 80)
    for d in sorted(os.listdir(clothes_dir)):
        dp = os.path.join(clothes_dir, d)
        if not os.path.isdir(dp):
            continue
        pkgs = []
        has_fc = False
        for root, _, fs in os.walk(dp):
            for f in fs:
                fl = f.lower()
                if fl.endswith(".unitypackage"):
                    pkgs.append(f)
                    try:
                        with tarfile.open(os.path.join(root, f), "r:gz") as tf:
                            for m in tf.getmembers():
                                if m.name.endswith("/pathname") or m.name == "pathname":
                                    rel = tf.extractfile(m).read().decode("utf-8", errors="ignore").splitlines()[0].strip()
                                    if rel.lower().endswith((".fbx", ".prefab")) and is_fc_name(os.path.basename(rel)):
                                        has_fc = True
                                        break
                    except Exception:
                        pass
                elif fl.endswith(".fbx") and is_fc_name(f):
                    has_fc = True
        print(f"{d:34s} | {'YES':6s} | {'YES' if has_fc else '-':8s} | {len(pkgs)} pkg(s)")


def convert_outfit(args):
    work_dir = tempfile.mkdtemp(prefix="vrc_outfit_")
    try:
        fbx_list, guid_to_path, mat_files, prefab_files, all_images = extract_outfit_sources(args.input, work_dir)
        picked = pick_best_fbx(fbx_list, prefer_fc=args.fc, explicit_fbx=args.fbx or "")
        if not picked:
            raise RuntimeError(f"No .fbx found in {args.input}")

        fbx_path, fbx_orig = picked
        print(f"[pipeline] selected FBX: {fbx_orig} (from {len(fbx_list)} candidates)")

        mat_map, mat_by_guid = parse_unity_mat_textures(mat_files, guid_to_path)
        mesh_mat_slots, inactive_meshes = parse_prefab_mesh_materials(prefab_files, mat_by_guid, prefer_fc=args.fc)
        fb_base, fb_norm = pick_fallback_textures(all_images)
        if fb_base or fb_norm:
            mat_map["*"] = {"base": fb_base, "normal": fb_norm, "double_sided": True}
        print(f"[pipeline] matched {len(mat_map)} mats, {len(mesh_mat_slots)//2} prefab mesh overrides, {len(inactive_meshes)} inactive meshes skipped")

        slug = args.name or re.sub(r"[^a-zA-Z0-9_\-]+", "_", os.path.basename(args.input.rstrip("\\/"))).strip("_").lower()
        if args.fc and not slug.endswith("_fc"):
            slug += "_fc"
        out_glb = os.path.join(args.out_root, args.avatar, f"{slug}.glb")

        cfg_path = os.path.join(work_dir, "job.json")
        with open(cfg_path, "w", encoding="utf-8") as f:
            json.dump({
                "fbx": fbx_path,
                "out": out_glb,
                "materials": mat_map,
                "mesh_materials": mesh_mat_slots,
                "max_tex": args.max_tex,
                "remove_meshes": list(set((args.remove_mesh or []) + inactive_meshes)),
            }, f, ensure_ascii=False, indent=2)

        cmd = [args.blender, "-b", "--python", BLENDER_HELPER, "--", cfg_path]
        print(f"[pipeline] running Blender -> {out_glb}")
        res = subprocess.run(cmd, check=False)
        if res.returncode != 0 or not os.path.exists(out_glb):
            raise RuntimeError(f"Blender export failed (code={res.returncode})")
        print(f"[pipeline] DONE -> {out_glb} ({os.path.getsize(out_glb) / 1024:.1f} KB)")
    finally:
        shutil.rmtree(work_dir, ignore_errors=True)


def main():
    p = argparse.ArgumentParser(description="VRChat Outfit -> DeskAvatar .glb Converter")
    p.add_argument("--scan", help="Scan a clothes directory and list Normal/FC support")
    p.add_argument("--input", help="Path to a single outfit directory containing .unitypackage or .fbx")
    p.add_argument("--avatar", default="Milltina", help="Target avatar subfolder under vrm/outfits/")
    p.add_argument("--name", help="Output .glb filename stem (default: folder name)")
    p.add_argument("--fbx", help="Optional substring to pick a specific FBX inside the package")
    p.add_argument("--fc", action="store_true", help="Prefer FlatChest / small body FBX if available")
    p.add_argument("--max-tex", type=int, default=1024, help="Max texture dimension (default: 1024)")
    p.add_argument("--remove-mesh", action="append", help="Optional mesh name(s) to exclude from export")
    p.add_argument("--blender", default=DEFAULT_BLENDER, help="Path to blender.exe")
    p.add_argument("--out-root", default=DEFAULT_OUTFITS_ROOT, help="Output root directory (default: vrm/outfits)")
    args = p.parse_args()

    if args.scan:
        scan_clothes_dir(args.scan)
    elif args.input:
        convert_outfit(args)
    else:
        p.print_help()


if __name__ == "__main__":
    main()
