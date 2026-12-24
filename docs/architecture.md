# Architecture

Masterkey has three parts that ship together: a server mod, a client plugin and an asset bundle. The weapon is built on top of the game's own underbarrel launcher (the M203): the game already knows how to mount, switch to, aim and fire a launcher. The mod changes what the launcher holds, how it feeds and how it looks.

```
 server mod ──(item templates, trader, locales)──► game database
     │
     └── /masterkey/v1/config ◄──(handshake)── client plugin ──(Harmony patches)──► game client
                                                     │
 asset bundle (model, prefab, animator) ◄────────────┘ loaded by the game through the item's prefab path
```

## Server mod (`server/`)

`Masterkey.Core` contains logic that does not depend on SPT and is unit tested; `Masterkey.Server` is the thin layer that talks to SPT through its dependency injection container.

On every server start:

1. **Configuration.** `config/config.jsonc` inside the mod folder is read. It is created with defaults on the first start, and out-of-range values fall back to defaults with a warning (`Config/`).
2. **Version check.** `Versioning/SptVersionCheck` compares the running SPT version with the supported one. The SPT metadata range in `Metadata.cs` decides whether SPT loads the mod at all.
3. **Item injection.** `Injection/` reads `bundles/bundle-manifest.json`, which is written by the bundle build and holds the prefab path. It then plans and applies the database changes:
   - the Masterkey item, cloned from the M203. It has four chamber slots: slot 0 is the chamber, slots 1–3 are the tube. All four accept 12 gauge;
   - a hidden companion item that carries the launcher settings;
   - the slot filters of the supported AR barrels;
   - handbook entries, locales and the trader offer.

   The trader offer is Peacekeeper by default and can be changed in the config. Every change is planned first and applied as a set, so a failure leaves the database untouched.
4. **Bots.** `Bots/BotPoolPlanner` and `Adapters/EconomyIntegrator` remove the item from bot loadouts and loot pools. Whether it can be sold on the flea market is a config setting applied to the item template.
5. **Profile safety.** `Safety/` scans profiles for Masterkey items. In uninstall mode it backs the profiles up to `backups/`, removes the items, writes `UNINSTALL_REPORT.txt`, and leaves everything else unchanged.
6. **Handshake route.** `Http/ConfigRoute` serves `/masterkey/v1/config`. The client uses it to confirm that the server part is installed and compatible, and to receive the values it needs: spread, feed settings and the configured behaviour.

## Client plugin (`client/`)

`Masterkey.Logic` contains everything that can be tested without the game. `Masterkey.Client` contains the plugin entry point and the Harmony patches.

### Start-up

`Framework/StartupSequence` runs once:

1. **Version gate.** The client build is read from the game executable's file version, and the SPT version is checked against the supported one. On a mismatch, every patch stays disabled and the player gets a notification (`MK-C005` and related codes).
2. **Handshake.** The plugin requests the server route on a background thread. If the request fails, the plugin is disabled with a notification.
3. **Patch targets.** `Framework/AnchorTable` lists every method the plugin patches, by type, name and parameter types. Each entry must resolve to exactly one method. If it does not, only its group is disabled and the rest keeps working.
4. **Feature groups.** Patches are applied per group (`Core`, `Feed`, `Firing`, `Animation`, `Hud`). `Framework/GroupStateMachine` tracks each group's state. An exception inside a patch disables that group instead of breaking the game.

### Feature groups

| Group | What it does | Main types |
|---|---|---|
| Core | Guards switching between the rifle and the Masterkey | `Patches/Core/SwitchGuard` |
| Feed | Turns the launcher's single chamber into chamber plus tube. A pure state machine (`Feed/FeedStateMachine`) decides what happens on trigger, pump, reload, sprint and switch-out. `Feed/FeedMapping` maps that state onto the four item slots so it survives saving and loading | `FeedBridge`, `FeedPersistence`, `Patches/Feed` |
| Firing | Lets the game's launcher fire a 12 gauge shell. The game generates the pellets; the plugin applies the shotgun spread and the selected aiming mode | `Firing/AimSolver`, `Firing/PelletPlanner`, `Patches/Firing` |
| Animation | Drives the custom animator controller in the bundle with trigger parameters, and times the pump and reload steps from animation events | `Animation/AnimationDriver`, `Logic/Animation` |
| Hud | Ammo check text and the optional on-screen counter | `Hud/HudPresenter`, `Feed/FeedText`, `Patches/Hud` |

A diagnostics file (`Framework/Diagnostics`) records the versions, group states and recent log lines for bug reports. `Framework/CompatCheck` warns about plugins known to conflict.

## Asset pipeline (`blender/`, `art/`, `unity/`, `tools/unity/`, `tools/anim/`)

```
extracted game models (GLB) ─┐
authored parts (.blend/.fbx) ─┼─► Blender pipeline ─► masterkey FBX + LODs + colliders ─┐
                              │   (blender/)          build_report.json                │
                              │                                                         ▼
animator spec (tools/anim) ───┴────────────────────────► Unity project (unity/) ─► raw bundle
                                                         PrefabBuilder, AnimControllerBuilder,
                                                         validators                    │
                                                                                       ▼
                                                         relink_bundle.py ─► final bundle + bundle-manifest.json
                                                         (points placeholder references at the game's own bundles)
```

- **Blender** (`blender/build_masterkey.py`, `blender/pipeline/`): assembles the model from the extracted 870 and M203 meshes and the authored parts, cuts and caps the M203 bracket, keeps the game's node names, builds LODs and colliders, and checks everything against `blender/config/masterkey_build.json`.
- **Unity** (`unity/MasterkeyAssets`): runs in batch mode only. `PrefabBuilder` and `PrefabValidator` build and check the prefab from `PrefabSpec.json`. `AnimControllerBuilder` builds the animator controller from `AnimControllerSpec.json`, which `tools/anim/controller_spec.py` generates. `AnimValidator` checks the clips against `AnimSpec.json`.
- **Relinking** (`tools/unity/relink_bundle.py`): textures, the arm rig and other game assets are not shipped. The bundle is built against local placeholders; their references are then rewritten to point at the matching assets in the game's own bundles, and the game's bundle hashes are checked against `build/baseline.json`.

## Error codes

Server messages use `MK-S###` and client messages use `MK-C###`. The codes appear in logs and in in-game notifications, so a player's report can be traced to the exact check that failed.
