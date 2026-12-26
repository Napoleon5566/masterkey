# Contributing

Thanks for your interest in Masterkey. This guide covers the development environment, the test suites, the asset build and the rules for changes.

## Ground rules

- **No game files in the repository.** Never commit extracted game assets (`assets_src/`), asset bundles, decompiled game code (`research/`), or code copied from the game. When a comment needs to refer to game code, write the type and member name, or a `file:line` reference to your local decompilation; do not paste the code itself. `tools/ci/check_repo_hygiene.py` blocks the common cases; run it before every commit.
- **Do not use the game's brand name** in the mod name, the release files or the release pages.
- **Develop against a separate SPT installation.** Do not point the tools at the installation you play on. The install script only writes to the two roots configured in `local.settings.json`, and it refuses to run while that installation's game or server is running.
- **Keep the environment local.** Tools are installed inside the repository folder (`.venv/`, `.uv/`, `.nuget/`, `.config/dotnet-tools.json`). Do not require global installs, `PATH` changes or user-level environment variables.

## Prerequisites

| Tool | Version | Needed for |
|---|---|---|
| Windows PowerShell | 5.1 (built into Windows) | all scripts (`.ps1` files must stay compatible with 5.1) |
| Git | any recent | |
| .NET SDK | 10 | server, client, tests |
| [uv](https://docs.astral.sh/uv/) | any recent | the repo-local Python 3.13 environment |
| Blender | 5.2 | building the model |
| Unity Editor | must match the game client exactly (see `tools/check-env.ps1` output) | building the asset bundle |
| SPT | the version `main` targets | compile references and testing |

## Setup

1. Copy `local.settings.example.json` to `local.settings.json` (ignored by Git) and fill in:

   | Key | Required | Meaning |
   |---|---|---|
   | `sptRoot` | yes | Root of your development SPT installation (contains `SPT_Runtime` and `BepInEx`). |
   | `blenderExe` | for the model build | Path to `blender.exe`. |
   | `unityExe` | for the asset build | Path to `Unity.exe` of the matching editor version. |
   | `assetRipperDir` | for asset extraction | Folder containing AssetRipper. |
   | `sptRootDaily` | no | A second installation with other mods, for compatibility testing. |

2. From the repository root:

   ```powershell
   .\dev.cmd check    # validate local.settings.json
   .\dev.cmd setup    # create .venv (Python 3.13, bpy, pytest, UnityPy) and restore .NET local tools
   .\dev.cmd shell    # open PowerShell with the MK_* environment variables set
   ```

3. In that shell, record the environment baseline:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-env.ps1 -WriteBaseline
   ```

   This writes `build/baseline.json` with the client build, SPT and Unity versions, file hashes and tool versions. Running `check-env.ps1` without arguments later compares the current environment with that baseline.

### `dev.cmd` commands

| Command | Action |
|---|---|
| `dev.cmd` or `dev.cmd shell` | PowerShell with the project environment |
| `dev.cmd setup` | create or update `.venv` and restore .NET local tools |
| `dev.cmd test [pytest args]` | Blender pipeline tests |
| `dev.cmd check` | validate settings only |
| `dev.cmd run <command> [args]` | run one command in the project environment |

## Tests

Run these inside `dev.cmd shell` (or prefix with `dev.cmd run`).

| Area | Command |
|---|---|
| Server | `dotnet test server/Masterkey.sln` |
| Client logic | `dotnet test client/Masterkey.Logic.Tests` |
| Blender pipeline | `.\dev.cmd test` |
| Python tools | `& .venv\Scripts\python.exe -m pytest tools/ci/tests tools/anim` |
| Environment check (fixtures only) | `powershell -NoProfile -ExecutionPolicy Bypass -File tools/tests/Test-CheckEnv.ps1` |
| Install script (fixtures only) | `powershell -NoProfile -ExecutionPolicy Bypass -File tools/tests/Test-InstallMasterkey.ps1` |
| Repository hygiene | `& .venv\Scripts\python.exe tools/ci/check_repo_hygiene.py` |
| Personal information | `& .venv\Scripts\python.exe tools/ci/check_privacy.py` |

Some tests read files from `sptRoot` (read only) and are skipped when it is not configured.

## Building and installing

```powershell
# Build and install into sptRoot (-Target daily installs into sptRootDaily)
powershell -NoProfile -ExecutionPolicy Bypass -File tools/install-masterkey.ps1 -Target test

# Uninstall (folders are moved to build\removed\, nothing is deleted)
powershell -NoProfile -ExecutionPolicy Bypass -File tools/install-masterkey.ps1 -Target test -Remove
```

When the installed bundle changes, the install script moves that installation's icon cache to `build\icon_cache_backups\`, because the game would otherwise keep showing the old icon.

### Model and asset bundle

If you only change the server or client code, you do not need to build the model. Take the asset bundle from the release package of the same version as your code (the bundle's prefab path and item setup must match the server code):

```powershell
# Puts the bundle, bundle-manifest.json and bundles.json from the zip into build/bundles/.
# SHA256SUMS.txt next to the zip is checked automatically when present.
& .venv\Scripts\python.exe tools/assets/use_release_bundle.py --zip <path>\Masterkey-2.0.1-SPT5.0.0.zip

# Then build, install and package without Blender or Unity.
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build-all.ps1 -SkipAssets
```

The install script (`tools/install-masterkey.ps1`) reads the same three files, so it works with an extracted bundle too. The tool refuses to replace a bundle already in `build/bundles/` unless you pass `--force`.

To change the model, textures or animations, build the bundle yourself. The asset pipeline needs extracted game models; see [docs/asset-extraction.md](docs/asset-extraction.md).

```powershell
# Blender: build the model (output in assets_src/built/)
& $env:MK_BLENDER_EXE -b -P blender/build_masterkey.py -- --config blender/config/masterkey_build.json --save-blend assets_src/built/masterkey.blend

# Unity: generate the local SDK stubs once (never committed)
powershell -NoProfile -ExecutionPolicy Bypass -File tools/unity/fetch-sdk.ps1

# Unity: build the bundle (output in build/bundles/)
powershell -NoProfile -ExecutionPolicy Bypass -File tools/unity/build-bundle.ps1
```

- The Blender build always writes `assets_src/built/build_report.json`; its `status` must be `ok`. Game node names must not be renamed.
- The bundle build rewrites references to placeholder assets so they point at assets inside the game's own bundles, and checks the hashes of those bundles against `build/baseline.json`. After a game update, follow the error message: run `tools/unity/relink_bundle.py --plan-baseline`, review the differences, then `--apply-plan`.
- After editing an authored `.blend` file, re-export it with `tools/export_authored.py`; the hygiene check compares it with `art/authored/inspection.json`. The export also clears the file browser's last folder that Blender saves in the `.blend` (your Documents folder by default) and makes the absolute paths Blender writes into the FBX relative, so neither file carries your machine's paths.

### Release package

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build-all.ps1              # everything
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build-all.ps1 -SkipAssets  # reuse build\bundles
```

`build-all.ps1` runs the tests, the Blender and Unity builds, the .NET release build, the checks and `tools/package_release.py`. The zip and `SHA256SUMS.txt` are written to `build/release/`. The version number lives in `Directory.Build.props`.

## Coding conventions

- Keep game-independent logic in `Masterkey.Core` (server) and `Masterkey.Logic` (client) and cover it with unit tests; keep the SPT- and game-facing layers thin.
- Every patch target is listed in `client/Masterkey.Logic/Framework/AnchorTable.cs` and must resolve to exactly one method; a failed lookup disables only the affected feature group, never the whole plugin.
- User-visible messages carry an error code (`MK-S###` for the server, `MK-C###` for the client). Reuse the existing codes where they fit.
- PowerShell scripts: compatible with Windows PowerShell 5.1, saved as UTF-8 with BOM (or plain ASCII), run with `powershell -NoProfile -ExecutionPolicy Bypass -File`.
- Python: only the repo-local `.venv`; add dependencies to `blender/requirements-dev.txt` and run `dev.cmd setup`.

## Commits and pull requests

- One logical change per commit, with a short imperative subject line in English (for example `Port the server mod to SPT 5.0`).
- Run the relevant tests, `tools/ci/check_repo_hygiene.py` and `tools/ci/check_privacy.py` before pushing.
- Keep personal information out of the repository and its history. `tools/ci/check_privacy.py` scans every branch, tag and past version, including binary files (`.blend`, `.fbx`, DLLs, asset bundles) and commit metadata, for your user folder, user name, computer name, local paths and private email addresses; list anything else you want it to look for (for example your real name) under `privateTerms` in `local.settings.json`. Use your GitHub `noreply` address as the commit email (`git config user.email <id>+<user>@users.noreply.github.com`).
- Describe how you verified in-game behaviour in the pull request: which SPT version, which steps, what you saw.
