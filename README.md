# RenoDX MFG Unlocker v1.8.1 Stable

RenoDX MFG Unlocker is a Windows x64 desktop utility by **ExiZz** for installing and managing the official MFG Unlock ReShade Add-on, Standalone and x86 Helper64 releases, editing supported settings, and checking the components associated with a game.

[Download the latest stable release](https://github.com/ExiZz1/RenoDX-MFG-Unlocker/releases/latest) · [What's new](CHANGELOG.md) · [Build instructions](BUILDING.md)

Windows x64, self-contained. Choose the actual game EXE and graphics API. Use ReShade Add-on with full add-on support or Standalone with a free proxy slot. For supported x86 DX9 and DX11 games without anti-cheat, choose Helper64 with DXVK. The x86 DX11 and Vulkan runtime paths still await in-game verification.

On Home, review the selected components, file destinations and backups before confirmation. Close the game before changing files. Reopen it to check the effect. Scene Feed can add frame generation in supported games without native FG. Experimental DLSS/DLAA can be unavailable even when FG works, as observed with no_depth in The Witcher DX9. If antivirus protection blocks a file, stop and check Protection history.

MFG Settings checks each supported host and target INI. Restore uses the original bytes for unchanged files and can offer selective recovery when unrelated settings have changed. A subsequent edit to the same setting blocks automatic replacement.

Frame Warp tuning does not enable Frame Warp. Enabled, RuntimePath and TraceCsv remain read-only in that section. The optional NVIDIA runtime is not bundled or installed. An observed module does not establish active frame generation.

## Game Library

Steam discovery refreshes in the background. Use the Unavailable filter for missing games. You can also add games manually. Choose the component EXE and graphics API for each game, browse cards or a list, and pin favorites to the top with a star. Back and Forward move between pages and restore relevant context. Open **Component status** from a game’s menu for a compact report with the checked EXE, scan time, known versions and separate groups for findings and issues.

## MFG Unlock, settings and runtime components

- **MFG Unlock and Adaptive Core.** Browse official releases and inspect installed addon evidence. The source analyzer can discover declarations and recover typed metadata when it understands their contract. Source compatibility, binary provenance, edit permission and actual runtime activity are evaluated separately. An unknown or changed contract can leave a setting read-only. Protected definitions and the signed settings catalog remain in effect.
- **MFG Settings.** Search General, Advanced and Other, manage favorites and profiles, review configuration history, and preview before applying supported changes. NVIDIA DLSS-G, Intel XeMFG (CUDA) and experimental XMX depend on addon and runtime capabilities. Generator selection leaves independent settings such as HUD stabilization and Vulkan options under your control.
- **NVIDIA and Intel.** Use verified SDK workflows, supported manual NVIDIA DLL management, and reviewed Intel XeMFG / XeLL setups. Review component versions, file destinations and the installation preview. Hosted Streamline and Add Frame Generation remain subject to their existing verification gates.
- **ReShade.** Inspect local proxies and launch the verified official Full Add-on Support setup for manual installation. Follow the setup’s own compatibility warnings. Keep a separate backup for changes made by external installers.
- **Diagnostics and recovery.** Runtime Diagnostics distinguishes files found on disk from modules observed in a session. Export a redacted report and review it before sharing. Supported changes use authenticated backup and Restore records. Restore checks for later external changes before replacing anything.

## Requirements and installation

You need Windows x64. The ZIP includes the .NET Desktop Runtime. Each game still needs its own supported GPU, drivers, graphics API, compatible distribution and any required runtime components.

1. Download the Windows x64 ZIP from [GitHub Releases](https://github.com/ExiZz1/RenoDX-MFG-Unlocker/releases).
2. Extract the complete archive to a writable application folder outside your games and run `RenoDX MFG Unlocker.exe`.
3. Select a game and confirm its runtime EXE. Close the game before installing components or editing supported settings.
4. Review the proposed paths and changes before applying them. Keep your existing application data and recovery storage when updating.

Eight interface languages can be switched in Preferences. English, Українська, Polski, Deutsch, Español, Français, Čeština and Português (Brasil). Preferences also includes font, text scale and density controls. Original upstream descriptions may appear in their source language.

## Application updates

**Check for Updates** reads the official GitHub Stable channel. Startup checks are optional. The ZIP alone is sufficient for a manual update. Keep the existing library, preferences, profiles, history and recovery data.

**Download and Install** is a separate, user-confirmed GitHub workflow. It requires the release ZIP, its matching manifest and an RSA-PSS/SHA-256 signature validated against the embedded owner public key. Update replacement targets the application executable and uses rollback safeguards. The app update channel, original addon releases and settings catalogs are independent.

## Compatibility limits

- Recognition of an upstream setting does not grant permission to edit it. Unsupported storage or runtime behavior, changed contracts and unknown dependencies can require further review or a new adapter.
- XMX and Vulkan paths are experimental where offered. Hosted Streamline remains limited to eligible setups. The utility does not distribute a DLSS 5 Neural Rendering runtime or authorize its loader or install paths.
- An absent DLL can be optional. A different file hash is evidence of a difference from the reference. Files found on disk do not prove compatibility, loading or active frame generation.
- Use mods only where permitted by the game. Keep backups before changing game files.

## Community and support

Use [GitHub Discussions](https://github.com/ExiZz1/RenoDX-MFG-Unlocker/discussions) for feedback or questions and [GitHub Issues](https://github.com/ExiZz1/RenoDX-MFG-Unlocker/issues) for bugs and feature requests. The in-app feedback card opens the same service in your browser. Attach diagnostic data only after reviewing and redacting it.

## Credits and licensing

Utility by **ExiZz**. The original [MFG Unlock](https://github.com/mavismmg/MFGAdaUnlock-RenoDx) addon is by **Mateus Jorge / mavismmg and contributors**. Thanks to the teams behind [ReShade](https://reshade.me/), [NVIDIA Streamline](https://github.com/NVIDIA-RTX/Streamline), [Intel XeSS](https://github.com/intel/xess) and [.NET](https://dotnet.microsoft.com/).

RenoDX MFG Unlocker is **Source Available**. See [LICENSE](LICENSE) for personal non-commercial use, source review and the conditions on modification or redistribution. Third-party components retain their own terms, including the [upstream MIT license](LICENSES/MFGUnlock-Metadata-MIT.txt). See [Third-party notices](THIRD_PARTY_NOTICES.md) for attribution and distribution details.
