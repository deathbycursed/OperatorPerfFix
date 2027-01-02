# OperatorPerfFix

v0.2.4 is an unofficial MelonLoader and BepInEx 6 IL2CPP mod for OPERATOR v0.10.0.4595 (Unity 6000.7.1f1).

> **Disclaimer:** This mod is full of AI slop. If you don't know what's going on, neither do I. Unofficial third-party mod, not affiliated with Vector Interactive. Use at your own risk.

## What's New in v0.2.4

- **F11 camera updates.** Enabling the HDRP profile or loading a map scans the scene once. After that, the mod tracks new cameras through `HDAdditionalCameraData.OnEnable`. Switching to a scope no longer triggers a full scene scan when the hook is active.
- **Fallback.** If the hook is unavailable, the mod uses the v0.2.2 behavior and rescans when the active cameras change or after ten seconds. Shadow distance checks run separately.
- **Diagnostics.** The log reports the HDRP scan duration and unusually slow shadow volume scans.
- The optional hitch and hang logger defaults to `HangLog = false`. To enable it, set `HangLog = true` under `[OperatorPerfFix]` in your loader’s configuration file and restart the game. It writes `hang.log` to the diagnostics folder and can save a stack-only minidump in that folder when a stall lasts 8 s or longer (up to three dumps per session). **Keep `.dmp` files private.** Thread stacks can contain personal data.

## What it fixes

- **Large-map FPS drops and stutter.** The `staticShadowCaster` flag was missing on 100% of the surveyed casters on Strait of Hormuz and 99% on Kandahar Night. HDRP volumes pushed shadow distance to 500–2,000 m, and GPU Resident Drawer occlusion culling was disabled. The F9 hotfix marks eligible static casters, caps shadow distance, and enables occlusion culling. F11 reduces the cost of HDRP passes. Use F10 to see the frame times or record a comparison.
- **DX11 Alt-Tab freeze.** After switching windows, `WaitForLastPresentationAndGetTimestamp` could enter an `INFINITE` wait and freeze the game permanently. The mod caps the wait at 1000 ms by default. This fix runs independently of F9 and F11 and changes process memory only. Game files on disk stay intact.

## Measured results

These results come from earlier MelonLoader tests on an RTX 5070 12GB with DirectX 11. They measure the combined fixes. Each pair shows the same map with the fixes off and then with both the F9 hotfix and F11 profile on.

![Logar Province Day Before/After](docs/perffix_thumbnail_logar.png)

![Measured Results Across 3 Maps](docs/perffix_benchmark_3maps.png)

| Map | Average FPS | GPU frame time | Other measurements |
| --- | ---: | ---: | --- |
| Logar Province Day | 59.4 → 98.1 (+65%) | 16.6 → 10.1 ms (−39%) | Shadow distance 500 → 150 m |
| Kabul Day | 105.8 → 142.2 (+34%) | 9.5 → 6.3 ms (−34%) | |
| Kandahar Night | 121.2 → 195.4 (+61%) | 8.2 → 5.0 ms | 1% low 64.8 → 100.7 fps, peak 220.5 fps, 80,331 static casters fixed |

## Controls

| Key | Action |
| --- | --- |
| F9 | Toggle the large-map hotfix. It starts enabled by default. |
| F10 | Toggle the live telemetry overlay and CSV logging to `perf_telemetry.csv` in the diagnostics folder. |
| F11 | Toggle the HDRP performance profile. Enable the F9 hotfix to apply it. |

## Installation

**Install one DLL for your loader.** Close OPERATOR first.

| Loader | Download | Destination |
| --- | --- | --- |
| MelonLoader 0.7.5 | [`OperatorPerfFix.MelonLoader.dll`](https://github.com/deathbycursed/OperatorPerfFix/releases/download/v0.2.4/OperatorPerfFix.MelonLoader.dll) | `Mods/` |
| BepInEx 6 IL2CPP (Windows x64) | [`OperatorPerfFix.BepInEx.dll`](https://github.com/deathbycursed/OperatorPerfFix/releases/download/v0.2.4/OperatorPerfFix.BepInEx.dll) | `BepInEx/plugins/` |

**MelonLoader upgrade.** Remove the old `Mods/OperatorPerfFix.dll` before copying the renamed file. If you already installed the original v0.2.4 DLL, you can keep it. Its contents are identical.

**BepInEx** is a test build of the same version. Plugin metadata, settings import and game function addresses passed offline checks. Live gameplay is unverified. Use a separate game installation for each loader.

### MelonLoader setup

1. Install [MelonLoader v0.7.5](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.5) for OPERATOR.
2. Before the first launch, get the metadata v112-capable `Cpp2IL-net9-win-x64.zip` from [Cpp2IL](https://github.com/SamboyCoding/Cpp2IL) at commit [`aa09dc95`](https://github.com/SamboyCoding/Cpp2IL/commit/aa09dc95) or newer. Keep the ZIP intact and place it in the game folder as `MelonLoader\Dependencies\Il2CppAssemblyGenerator\Cpp2IL_2022.1.0-pre-release.22.zip`.
3. Install the MelonLoader DLL listed above.

### BepInEx setup

This Windows x64 build targets Unity 6000.7.1f1. The plugin passed offline checks. Its in-game behavior still needs confirmation.

1. Use a clean copy of OPERATOR. Keep your MelonLoader installation separate. If you already have a working BepInEx IL2CPP setup that supports metadata v112, skip to step 4.
2. Download [prepare_loader.py](https://github.com/deathbycursed/OperatorPerfFix/raw/refs/heads/main/prepare_loader.py) and run `python prepare_loader.py` with Python 3.9 or newer. It downloads [BepInEx Unity IL2CPP build 794](https://builds.bepinex.dev/projects/bepinex_be), Cpp2IL.Core and LibCpp2IL development build 1788, and the Unity base libraries. The script checks each download against its SHA-256 digest and creates a new `Loader-794` directory. Build 794 ships with a Cpp2IL version that predates [metadata v112 support](https://github.com/SamboyCoding/Cpp2IL/pull/636).
3. Copy the contents of `Loader-794` next to the game executable. Launch the game once. Check that `BepInEx/interop/Assembly-CSharp.dll` exists before installing plugins.
4. Close the game. Place `OperatorPerfFix.BepInEx.dll` in `BepInEx/plugins/`. Check `BepInEx/LogOutput.log` for `OperatorPerfFix` on startup.

On first launch, the plugin imports matching settings from the `[OperatorPerfFix]` section of `UserData/MelonPreferences.cfg` if present. It leaves the old file untouched. The new settings file is `BepInEx/config/deathbycursed.OperatorPerfFix.cfg`. Strict address checks default to on. Hang logging defaults to off. Enable the hotfix with F9 or toggle the profile with F11 to reload settings.

## Build from source

Both targets use the same project. Install the .NET SDK and start the game once with the selected loader to generate its interop assemblies. From the repository root, choose the command for your loader and point `GameDir` at the corresponding installation.

```powershell
dotnet build OperatorPerfFix.csproj -c Release -p:Loader=MelonLoader -p:GameDir="D:/Games/OPERATOR-ML"
dotnet build OperatorPerfFix.csproj -c Release -p:Loader=BepInEx -p:GameDir="D:/Games/OPERATOR-BEP"
```

The build puts the loader-specific DLL in `bin/Release/packages/`. MelonLoader is the default target.

## Configuration and updates

Diagnostics go to `UserData/OperatorPerfFix/` with MelonLoader and `BepInEx/OperatorPerfFix/` with BepInEx.

For MelonLoader, edit the `[OperatorPerfFix]` section in `UserData\MelonPreferences.cfg` to change hotkeys and rendering settings. Keep `StrictRvaCheck = true` so hooks with unexpected addresses are skipped after a game update. Restart the game after changing the presentation wait timeout.

**Multiplayer.** The mod does not bypass `CodeModChecksum`. Multiplayer sessions can enforce their own mod requirements.

**Uninstall.** Close the game and remove the installed DLL from the folder listed above.
