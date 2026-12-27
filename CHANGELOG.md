# RenoDX MFG Unlocker v1.8.1 Stable by ExiZz

## Standalone proxy compatibility

- Installing or updating Standalone now asks for confirmation when another proxy DLL can remain in place. The installer rechecks the other DLLs before writing. Occupied target slots and conflicting MFG Unlock installations remain protected.
- Fixed a duplicate proxy filename in the installed Standalone status on Home.

Compatibility with third-party proxies depends on the game and the components involved.

# RenoDX MFG Unlocker v1.8.0 Stable by ExiZz

Windows x64, self-contained. This independent manager installs and configures official [MFG Unlock](https://github.com/mavismmg/MFGAdaUnlock-RenoDx) builds by Mateus Jorge (mavismmg) and contributors.

## What's new

- Choose ReShade Add-on, Standalone or the x86 Helper64 kit on Home. The manager reads the game EXE architecture and shows available packages for the selected method.
- Install official MFG Unlock 2.x binaries even when optional source analysis is unavailable. Settings still require separate evidence.
- Review DXVK and selected Scene Feed, Streamline and experimental DLSS/DLAA files together before confirming a transaction. The x86 route is for DX9 or DX11 games without anti-cheat.
- Adaptive Core recognizes the newer source layout. Supported settings can be backed up and restored selectively while preserving unrelated edits. Conflicts on the same key require review.
- The library refreshes automatically, hides unavailable games and shows version changes. Offline package information is labeled as last known.
- Helper64 can be reinstalled after Restore with recognized settings, inactive session markers and rotated logs intact. Unknown files and active sessions still block installation.
- Installation previews keep both action buttons visible while you scroll through full paths and SHA-256 details.

# RenoDX MFG Unlocker v1.7.1 Stable

- Restored the ten Standalone editors on MFG Unlock 1.13.0, including FidelityFX and the paired generation method.
- Added 17 settings for verified D3D12 installations of both hosts. These cover 13 Frame Warp preferences, panel scaling, overlay scale, opacity and shortcut.
- Scoped new settings by INI file, section and key. Preview and Save revalidate the selected host and applicable evidence.
- Added optional nvngx_latewarp.dll diagnostics. Disk presence, publisher verification and observed loading are reported separately.
- Added a signed v2 fallback for reviewed contracts while retaining v1 and the protected R2 catalog.
- Fixed settings validation when the displayed path contains braces.

# v1.7.0

- Added official Standalone release management, installation and recovery.
- Added separate settings evidence for both hosts and ten verified Standalone editors.
- Fixed Intel Preview and Commit for a verified Standalone host.
- Fixed diagnostics tab separation, Core log coverage and compact layout regressions.
# RenoDX MFG Unlocker v1.6.0

Changes since v1.5.2 Stable:

- **Adaptive Core.** Improved analysis of official MFG Unlock source, declaration discovery and per-feature compatibility evidence. Independent settings can still be recognized when another part of a release changes. Release version parsing now handles compatible tag forms while retaining exact identities for provenance.
- **Safe settings editing.** Supported parameters still follow verified storage, preview, permission and Restore checks. Recognized settings with incomplete evidence remain read-only. Settings catalogs, profiles and change history are retained.
- **Game Library.** Pin favorite games with a star in cards or list view. Back and Forward restore page context. Component status now opens a compact, separate report with scan time, known versions and a Runtime Diagnostics shortcut.
- **Clearer component reporting.** Disk findings, reference differences, unconfirmed absences and restore conflicts are distinct. A missing optional DLL does not imply a broken game.
- **Support and interface.** Direct GitHub Discussions and Issues actions, a localized issue draft, and a cleaner title bar with the update action beside the application version. All eight interface languages remain available.
- **Maintenance.** Preserved the managed installer, backup, signed update and recovery safeguards while improving diagnostics and validation of upstream changes.

**Limits.** Declaration recognition does not confer write permission or guarantee compatibility with a future addon. Hosted Streamline retains its existing applicability gates. DLSS 5 Neural Rendering runtime, loader and additional write destinations remain outside this release.
