# Extracting game assets

The model and bundle builds need some of the game's models (the Remington 870, the M203, the arms) extracted into `assets_src/extracted/`. These files stay on your machine: `assets_src/` is ignored by Git and must never be committed or redistributed. You do not need this step to work on the server or client code: take the bundle from a release package instead (see [CONTRIBUTING.md](../CONTRIBUTING.md#model-and-asset-bundle)).

> **SPT 5.0 status (tested 2026-12-25)**
> - AssetRipper 2.0.0 cannot read SPT 5.0 (Unity 6000.5) files: it finds the bundles but loads no assets. The steps below work on SPT 4.1.3 only.
> - The meshes the pipeline uses are identical in SPT 4.1.3 and 5.0 (vertex counts, indices and positions compared with `UnityPy`), so use an extraction made from SPT 4.1.3.
> - Textures and the arm rig do not need to be extracted: the bundle uses them from the player's own game files.

## 1. Get AssetRipper 2.0.0

- Download the free build from the official release: <https://github.com/AssetRipper/AssetRipper/releases/download/2.0.0/AssetRipper_win_x64.zip> (GPL-3.0).
- Verify the SHA-256:

  ```powershell
  (Get-FileHash "<download folder>\AssetRipper_win_x64.zip" -Algorithm SHA256).Hash
  # 9A7EF0E7C5C3EA5B90B4E6D855E2D98D5F7EC8C3F9E26FCCBC194C6A7B01BAF7
  ```

- Extract it outside the repository and outside any SPT installation, and set `assetRipperDir` in `local.settings.json`.

## 2. Stage the input

`tools/assets/extract_targets.json` lists the bundles the pipeline needs. The staging tool expands their dependencies with the game's own `Windows.json` and copies the bundles and the managed assemblies into a staging folder. It only reads from the SPT installation.

```powershell
& .venv\Scripts\python.exe tools/assets/bundle_closure.py --stage assets_src/ar_input
```

It exits with 0 and prints two `[closure]` lines; on SPT 4.1.3 that was 37 bundles and 170 assemblies, about 840 MB. The staging folder must be empty, otherwise it exits with 2.

## 3. Configure AssetRipper

Start `AssetRipper.GUI.Free.exe`; it opens a local page in your browser. Open **Settings**, change only the first row below, and make sure the rest are at these values:

| Section | Option | Value |
|---|---|---|
| Import | **Script Content Level** | **Level 1** (default is Level 2) |
| Import | Skip StreamingAssets Folder | off |
| Import | Bundled Assets Export Mode | Direct Export |
| Import | Remove Nullable Attributes, Publicize Assemblies | off |
| Import | Default Version, Target Version | `0.0.0a0` (do not enter the game version) |
| Import (Experimental) | Enable Prefab Outlining | off |
| Export | Image Export Format | Png |
| Export | Shader Export Format | Dummy Shader |
| Export | Script Export Format | Hybrid |

Settings can only be changed before loading.

## 4. Load and export

> **Warning:** AssetRipper deletes everything in the export folder before exporting. Use exactly the two folders below; never point it at `assets_src\extracted` itself or at the repository root.

1. On the **Commands** page, load `<repo>\assets_src\ar_input` and wait until loading finishes (the shader bundle takes a while).
2. Set the export path to `<repo>\assets_src\extracted\primary`, leave **Create Subfolder** unchecked, and click **Export Primary Content**. This provides the GLB models for Blender.
3. Without resetting, change the path to `<repo>\assets_src\extracted\unity` and click **Export Unity Project**. This provides prefabs, materials, animator controllers and animation clips for the Unity build and the animation tools.

Reserve at least 10 GB of disk space; textures grow when they are converted to PNG.

## 5. Check the result

- In AssetRipper's log, the number of lines containing `Asset bundle '` must equal the number of staged bundles. Several bundles share the name `client_assets`; a lower count means some were skipped.
- `assets_src\extracted\primary` contains `*.glb`; `assets_src\extracted\unity` contains `*.prefab`, `*.controller` and `*.anim` files.
- The 870, the M203 and the arms (`hands_skin`) are present.

You can delete `assets_src\ar_input` afterwards. Continue with the model and bundle build in [CONTRIBUTING.md](../CONTRIBUTING.md#model-and-asset-bundle).
