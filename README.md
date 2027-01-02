# OperatorPerfFix

v0.2.4 is an unofficial MelonLoader mod for OPERATOR v0.10.0.4595 (Unity 6000.7.1f1).

> **Disclaimer:** This mod is full of AI slop. If you don't know what's going on, neither do I. Unofficial third-party mod, not affiliated with Vector Interactive. Use at your own risk.

## What's New in v0.2.4

- **F11 camera updates.** Enabling the HDRP profile or loading a map scans the scene once. After that, the mod tracks new cameras through `HDAdditionalCameraData.OnEnable`. Switching to a scope no longer triggers a full scene scan when the hook is active.
- **Fallback.** If the hook is unavailable, the mod uses the v0.2.2 behavior and rescans when the active cameras change or after ten seconds. Shadow distance checks run separately.
- **Diagnostics.** The log reports the HDRP scan duration and unusually slow shadow volume scans.
- The optional hitch and hang logger defaults to `HangLog = false`. To enable it, set `HangLog = true` under `[OperatorPerfFix]` in `UserData/MelonPreferences.cfg` and restart the game. It writes `UserData/OperatorPerfFix/hang.log` and can save a stack-only minidump in that folder when a stall lasts 8 s or longer (up to three dumps per session). **Keep `.dmp` files private.** Thread stacks can contain personal data.

## What it fixes

- **Large-map FPS drops and stutter.** The `staticShadowCaster` flag was missing on 100% of the surveyed casters on Strait of Hormuz and 99% on Kandahar Night. HDRP volumes pushed shadow distance to 500–2,000 m, and GPU Resident Drawer occlusion culling was disabled. The F9 hotfix marks eligible static casters, caps shadow distance, and enables occlusion culling. F11 reduces the cost of HDRP passes. Use F10 to see the frame times or record a comparison.
- **DX11 Alt-Tab freeze.** After switching windows, `WaitForLastPresentationAndGetTimestamp` could enter an `INFINITE` wait and freeze the game permanently. The mod caps the wait at 1000 ms by default. This fix runs independently of F9 and F11 and changes process memory only. Game files on disk stay intact.

## Measured results

These results come from earlier tests on an RTX 5070 12GB with DirectX 11. They measure the combined fixes. Each pair shows the same map with the fixes off and then with both the F9 hotfix and F11 profile on.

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
| F10 | Toggle the live telemetry overlay and CSV logging to `UserData\OperatorPerfFix\perf_telemetry.csv`. |
| F11 | Toggle the HDRP performance profile. Enable the F9 hotfix to apply it. |

## Installation

1. Install [MelonLoader v0.7.5](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.5) for OPERATOR.
2. Before the first launch, get the metadata v112-capable `Cpp2IL-net9-win-x64.zip` from [Cpp2IL](https://github.com/SamboyCoding/Cpp2IL) at commit [`aa09dc95`](https://github.com/SamboyCoding/Cpp2IL/commit/aa09dc95) or newer. Keep the ZIP intact and place it in the game folder as `MelonLoader\Dependencies\Il2CppAssemblyGenerator\Cpp2IL_2022.1.0-pre-release.22.zip`.
3. Download `OperatorPerfFix.dll` from the [v0.2.4 release](https://github.com/deathbycursed/OperatorPerfFix/releases/tag/v0.2.4), close the game, and place the DLL in `<OPERATOR>\Mods\`. To upgrade, replace the existing DLL in that folder. Launch the game.

## Build from source

Install the .NET SDK 6 or later and launch the game once with MelonLoader to generate the interop assemblies. From the repository root, run the following command with your OPERATOR install path.

```powershell
dotnet build OperatorPerfFix.csproj -c Release -p:GameDir="C:\Program Files (x86)\Steam\steamapps\common\OPERATOR"
```

The build writes `bin\Release\net6.0\OperatorPerfFix.dll`.

## Configuration and updates

Edit the `[OperatorPerfFix]` section in `UserData\MelonPreferences.cfg` to change hotkeys and rendering settings. Keep `StrictRvaCheck = true` so hooks with unexpected addresses are skipped after a game update. Restart the game after changing the presentation wait timeout.

**Multiplayer.** The mod does not bypass `CodeModChecksum`. Multiplayer sessions can enforce their own mod requirements.

**Uninstall.** Close the game and delete `Mods\OperatorPerfFix.dll`.
