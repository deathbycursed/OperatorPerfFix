# OperatorPerfFix v0.2.4 · MelonLoader

Changes since [v0.2.2](https://github.com/deathbycursed/OperatorPerfFix/releases/tag/v0.2.2) for OPERATOR v0.10.0.4595.

**Switching to a scope no longer triggers a full HDRP scene scan when the new camera hook is active.** This change targets short frame-time spikes while using the F11 performance profile.

## What changed

| Trigger | v0.2.2 | v0.2.4 with the camera hook active |
| --- | --- | --- |
| Enable the profile or load a map | Scan the scene for cameras and effects | Scan once when the profile is applied |
| Activate a camera, for example by aiming through a scope | Rescan the scene when the active camera set changes | Register the camera and apply the profile on the next update |
| Keep the profile active for ten seconds | Repeat the HDRP scene scan | Reuse the existing lists |

The mod also picks up the player menu’s HTraceAO component if it appears after the initial scan. This keeps ambient occlusion disabled when your profile requests it.

## Compatibility and diagnostics

- **Automatic fallback.** If the game version check fails for `HDAdditionalCameraData.OnEnable` or the hook cannot be installed, the mod returns to the v0.2.2 scan schedule. Keep `StrictRvaCheck = true`.
- **Scan timing.** Look for `[HDRP] Scene scan took` in the MelonLoader log to see the duration and the numbers of cameras and effects found. The mod also logs unusually slow shadow volume scans under `[Shadow]`.
- **Shadow distance.** Shadow volumes still have their own ten-second scan. The mod can check them sooner if the camera’s shadow distance exceeds the cap or cannot be read.

## Upgrading from v0.2.2

Close OPERATOR and replace `Mods/OperatorPerfFix.dll`. Keep your existing `[OperatorPerfFix]` settings in `UserData/MelonPreferences.cfg`. No new key bindings are required.

The F9 hotfix starts enabled by default. Press F11 to toggle the HDRP profile and F10 to check frame times. The Alt-Tab fix is unchanged. The optional hang logger still defaults to `HangLog = false`.

[First-time installation for MelonLoader v0.7.5](https://github.com/deathbycursed/OperatorPerfFix#installation)
