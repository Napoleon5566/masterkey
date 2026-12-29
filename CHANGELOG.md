# Changelog

The version checks of Masterkey 1.1.1 accept SPT 4.1.3 to 4.1.7. 1.1.0 was tested in game on SPT 4.1.7; 1.1.1 has not been tested in game on any SPT version and is not guaranteed to work properly. The version check also requires game client build 40743. When it fails, the client features are disabled and a notice is shown. For SPT 5.0.0, use 2.x.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [1.1.1] - 2026-12-29

### Fixed
- Version error on SPT versions older than 4.1.7 (reported on 4.1.6). The 1.1.0 server mod was built against SPT 4.1.7, and the SPT server rejects mods built against a newer SPT than the one that is running. The server mod is now built against the SPT 4.1.2 packages, which are older than every supported version.

### Changed
- Packaging fails if the server mod references a newer SPT than the lowest supported version.

## [1.1.0] - 2026-12-29

Do not use this version on SPT 4.1.3 to 4.1.6; see 1.1.1.

### Changed
- Masterkey's own version checks accept SPT 4.1.3 to 4.1.7 instead of 4.1.3 only. Only 4.1.7 has been tested with 1.1.0.
- The server mod and the client plugin now use the same GUID, `com.napoleon5566.masterkey`. The client settings file is renamed to `BepInEx/config/com.napoleon5566.masterkey.cfg`, and the old `com.masterkey.underbarrel.cfg` is no longer read, so set the F12 settings again. Updating directly from 1.0.0 has not been tested; back up the profiles first.
- The server handshake no longer sends an internal implementation table that the client never used. Update the server and client parts together.
- The player guide describes what was seen when the mod was deleted without the uninstall mode on SPT 4.1.7. The recovery steps from 1.0.0 are removed.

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
