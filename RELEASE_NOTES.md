# OperatorPerfFix v0.2.4 for MelonLoader

For OPERATOR v0.10.0.4595 with MelonLoader v0.7.5. Close the game and replace `Mods/OperatorPerfFix.dll`. Keep your existing settings. See the [installation instructions](https://github.com/deathbycursed/OperatorPerfFix#installation) for first-time setup.

- **F11 camera updates.** Enabling the HDRP profile or loading a map scans the scene once. After that, the mod tracks new cameras through `HDAdditionalCameraData.OnEnable`. Switching to a scope no longer triggers a full scene scan when the hook is active.
- **Fallback.** If the hook is unavailable, the mod uses the v0.2.2 behavior and rescans when the active cameras change or after ten seconds. Shadow distance checks run separately.
- **Diagnostics.** The log reports the HDRP scan duration and unusually slow shadow volume scans.
- The optional hitch and hang logger defaults to `HangLog = false`. To enable it, set `HangLog = true` under `[OperatorPerfFix]` in `UserData/MelonPreferences.cfg` and restart the game. It writes `UserData/OperatorPerfFix/hang.log` and can save a stack-only minidump in that folder when a stall lasts 8 s or longer (up to three dumps per session). **Keep `.dmp` files private.** Thread stacks can contain personal data.
