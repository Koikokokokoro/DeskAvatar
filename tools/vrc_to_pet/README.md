# VRChat → DeskAvatar 转换流水线

本目录提供一套可复用的自动化脚本，用于将 VRChat 角色与服装（`.unitypackage` / `.fbx`）转换为 `DeskAvatar` 可直接实时加载的轻量化资产。

## 1. 服装转换流水线（VRChat 衣服 → 外挂 `.glb` 实时换装包）

核心脚本：[vrc_outfit_pipeline.py](./vrc_outfit_pipeline.py) + [blender_export_outfit.py](./blender_export_outfit.py)

### 原理
1. **自动解包**：扫描指定目录内的 `.unitypackage` 与散落 `.fbx`/贴图，自动解压并建立 `GUID → 资源文件` 索引。
2. **材质自动配对**：解析 Unity `.mat` YAML 文件中的 `_MainTex` / `_BumpMap` GUID 引用，自动为 Blender 材质绑定底色贴图与法线贴图（并将 2K/4K 贴图压缩至 `1024px` WebP）。
3. **无头导出 `.glb`**：调用 Blender 导出带完整骨骼蒙皮与 `Breasts_*` 形态键的轻量 `.glb`（通常 0.8~3 MB）到 `vrm\outfits\<角色名>\`。
4. **桌宠运行时重绑定**：`vrm_stage.html` 加载 `.glb` 后，通过逆绑定矩阵重映射直接绑定到当前 VRM 的实时骨架上，并自动启用 `polygonOffset` 防贴身边缘穿模。

### 常用命令

```powershell
# 1) 扫描整个 clothes 目录，查看所有衣服的大/小体型 (Normal / FC) 适配情况
python e:\agy-default\DeskAvatar\tools\vrc_to_pet\vrc_outfit_pipeline.py `
  --scan "E:\models\Milltina(ミルティナ)_ver1.01.1\clothes"

# 2) 一键转换单套衣服（默认输出到 vrm\outfits\Milltina\<目录名>.glb）
python e:\agy-default\DeskAvatar\tools\vrc_to_pet\vrc_outfit_pipeline.py `
  --input "E:\models\Milltina(ミルティナ)_ver1.01.1\clothes\Cross_maid" `
  --avatar Milltina

# 3) 优先导出平胸/小体型 (FC) 版本
python e:\agy-default\DeskAvatar\tools\vrc_to_pet\vrc_outfit_pipeline.py `
  --input "E:\models\Milltina(ミルティナ)_ver1.01.1\clothes\steelsnowflake" `
  --avatar Milltina --fc
```

转换完成后直接重新打开 `DeskAvatar` 设置 → `🎭 角色与模型 → 外挂服装包` 即可看到新衣服（无需重新编译 C#；服装严格按当前 VRM 文件名隔离在 `vrm\outfits\<模型名>\` 下，同步到 Release 运行目录时将 `--out-root` 指向 `bin\Release\net8.0-windows\vrm\outfits`）。

---

## 2. 素体角色转换流水线（VRChat 角色 FBX → VRM 0.x）

当前已有两套完整转换范例：
- **Milltina**：`E:\models\_milltina_work\build_vrm.py` + `finalize_vrm.py` → `E:\models\Milltina(ミルティナ)_ver1.01.1\VRM\Milltina.vrm`
- **SvartLilja**：`E:\models\_svartlilja_work\build_vrm.py` → `E:\models\SvartLilja\SvartLilja.vrm`

### 转换后必做 2 项检查（防发灰 / 防穿模）
1. **补齐 MToon `_ShadeTexture`**：Blender VRM 插件导出 VRM 0.x 时若未写入 `textureProperties._ShadeTexture`，暗部会被纯灰 `_ShadeColor` 覆盖导致黑衣/黑发/脸部泛白。导出后务必确保每个 MToon 材质的 `_ShadeTexture = _MainTex` 并校准暗部色。
2. **还原 Unity `.prefab` 默认 BlendShape 权重**：部分模型在原版 `.prefab` 中默认开启了收胸/防穿模形态键（如 `SvartLilja` 的 `FrontClose=1`、`Breast_Basis=1`、`Chest_Wide=1`、`Hip_Boost=1`），导出 VRM 后需检查并在 glTF `meshes[].weights` 中保留对应默认权重，避免衣服与素体穿模。

```powershell
& "D:\Steam\steamapps\common\Blender\blender.exe" -b --python "E:\models\_milltina_work\build_vrm.py" -- "E:\models\_milltina_work\config.json"
python "E:\models\_milltina_work\finalize_vrm.py" "E:\models\Milltina(ミルティナ)_ver1.01.1\VRM\Milltina.vrm"
```
