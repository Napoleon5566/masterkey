# Porting to a new game or SPT version

Masterkey supports exactly one SPT version per release. When SPT or the game client changes, use this checklist.

## 1. Environment and baseline

1. Install the new version into a **clean, separate** SPT folder and point `sptRoot` in `local.settings.json` at it.
2. Start the server once and the game once, then enter and leave a raid. The first start creates `SPT_Runtime/user/`. On IL2CPP clients, BepInEx generates `BepInEx/interop/` on the first game start; the client plugin compiles against those assemblies.
3. Update the expected versions in `tools/check-env.ps1` (client build, SPT version) and in its fixture test, then run:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-env.ps1 -WriteBaseline
   ```

## 2. Server

1. Build `server/Masterkey.sln` against the new installation and fix the compile errors.
2. Update `Versioning/SptVersionCheck` and the metadata range in `Masterkey.Server/Metadata.cs`.
3. Check that the item ids the mod clones or extends (`Masterkey.Core/ModIds.cs`) still exist in the new database.
4. Run `dotnet test server/Masterkey.sln`, then verify in game: the item exists, the trader sells it, and profiles load before and after uninstall mode.

## 3. Client

1. Decompile the new game assembly locally (the repository includes `ilspycmd` as a local .NET tool). Keep the output under `research/`, which is ignored by Git.
2. Check every entry of `client/Masterkey.Logic/Framework/AnchorTable.cs` against the new assembly. Each must resolve to exactly one method; `AnchorTableTests` does this automatically when `MK_SPT_ROOT` is set. For each missing or ambiguous entry, find the new method and update the table.
3. Update the required client build and SPT version in `client/Masterkey.Logic/Framework/Texts.cs`.
4. Run `dotnet test client/Masterkey.Logic.Tests`, then verify each feature group in game. Check the plugin log for group states; a group that is not `On` is disabled.

## 4. Assets

1. If the Unity version of the game changed, install the matching Unity Editor, set `unityExe`, open the project once in batch mode to upgrade it, and rebuild the bundle.
2. Compare the game models the pipeline uses (node names, meshes, arm rig, launcher animator states and events) with the previous version. If they changed, re-extract them ([asset-extraction.md](asset-extraction.md)) and adjust `blender/config/masterkey_build.json` or the animation specs. If they did not change, the previous extraction can be reused.
3. Run the bundle build. It checks the game bundle hashes against the new baseline; follow its instructions to re-plan the relinking.

## 5. Release

1. Update the supported version in `README.md`, `CHANGELOG.md`, `release/README.txt` and `tools/package_release.py`.
2. Bump the version in `Directory.Build.props`.
3. Run `tools/build-all.ps1`, install the package into a clean installation, and run through the full feature list in game, including uninstall mode.
