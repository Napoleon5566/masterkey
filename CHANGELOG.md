# Changelog

SPT 5.0.0 (client 48982) only. On other 5.0.x versions Masterkey warns and disables its features but keeps its item definitions. From 5.1 on, SPT loads no server mods at all (not only Masterkey) because of the version range, and puts away every item group that contains Masterkey (for example the rifle it is mounted on) until a Masterkey for the new version is installed. To take Masterkey out before upgrading, run the uninstall mode on 5.0.0 first.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [2.0.1] - 2026-12-26

### Changed
- The server mod and the client plugin now use the same GUID, `com.napoleon5566.masterkey`. The client settings file is renamed to `BepInEx/config/com.napoleon5566.masterkey.cfg`; settings changed in 2.0.0 (Aim, Hud and the `[Visibility]` switches) return to their defaults and can be set again in F12 or copied from the old `com.masterkey.underbarrel.cfg`, which can then be deleted. Profiles and items are not affected.

## [2.0.0] - 2026-12-25

Port to SPT 5.0. This version supports SPT 5.0.0 only; use 1.0.0 for SPT 4.1.3.

### Changed
- Supported version: SPT 5.0.0 (client 48982). SPT 4.1.3 is no longer supported.
- The server mod targets the SPT 5.0 server.
- The client plugin is rewritten for BepInEx 6 on the IL2CPP game client.
- The asset bundle is rebuilt with Unity 6000.5, and the animator controller follows the SPT 5.0 launcher layer layout.
- Settings (F12) show only Aim and Hud. The debug, compatibility and diagnostics settings are hidden by default and can be shown with the `[Visibility]` switches in the config file; while the diagnostics settings are hidden, the diagnostics hotkey and buttons are off.
- Masterkey keeps a diagnostics report up to date automatically (`BepInEx/plugins/Masterkey/diag/report.json`), written when the server handshake finishes and after warnings or errors.
- The server handshake no longer sends an internal implementation table that the client never used.
- Removal: the uninstall mode is now recommended rather than required. If the mod is deleted without it, SPT 5.0 puts away every item group that contains Masterkey (for example the whole rifle it is mounted on) and keeps the profile playable; reinstalling Masterkey puts the items back. The profile recovery steps for SPT 4.1.3 are removed from the player guide.

## [1.0.0] - 2026-11-16

### Added
- An underbarrel pump-action shotgun modelled after the KAC Masterkey: 12 gauge, one round in the chamber plus a three-round tube, mounted in the underbarrel slot of stock AR barrels.
- Surface textures for the custom parts (handguard, adapter, end cap and muzzle ring): black textured polymer, black anodised aluminium and phosphated steel.
- Custom animations for switching, firing, pumping, reloading one shell at a time, chamber checks, inspection, the inventory, and dragging the chambered round out and in.
- The trigger is ignored until the pump animation finishes; the hand starts reaching for the handguard as the shot fires.
- Like the stock M203: no durability, no malfunctions, and no effect on the rifle's ammunition, durability or malfunctions.
- Weight, ergonomics, recoil, velocity, spread and trader prices are configurable.
- An optional HUD in the lower right corner shows the chamber and tube contents (off by default).
- Settings (F12): aim like the M203 (default) or through the rifle's sight; show remaining ammunition like the game does (default) or as an exact count.
- Trader listing, and names and descriptions in every game language.
- Uninstall mode: backs up profiles and removes Masterkey items before the mod is deleted.
- Server and client version checks; on any version other than SPT 4.1.3 the features are disabled with a notice.
