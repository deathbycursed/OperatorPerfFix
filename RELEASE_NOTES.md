- With F11 active, aiming through a scope no longer triggers a full HDRP scene scan. The ten-second HDRP rescan is gone too. Both could cause short frame-time spikes.
- The profile now scans once when it is applied or a map loads, then picks up new cameras as they appear. If the camera hook is unavailable, the mod falls back to the v0.2.2 scan schedule.
- If your profile disables ambient occlusion, it now stays off even when the player menu loads it after the initial scan.

**Upgrading from v0.2.2.** Delete the old `Mods/OperatorPerfFix.dll` before adding the renamed file to avoid duplicate copies.

**Choose one DLL** for your loader. The BepInEx 6 IL2CPP build passed offline checks. In-game testing is pending.

[Installation instructions](https://github.com/deathbycursed/OperatorPerfFix/blob/main/README.md#installation)
