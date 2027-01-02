using System;
using System.Collections.Generic;
using System.Linq;
#if BEPINEX
using BepInEx.Configuration;
#else
using MelonLoader;
#endif
using UnityEngine;

namespace OperatorPerfFix;

#if BEPINEX
/// <summary>The [OperatorPerfFix] section of the BepInEx plugin configuration.</summary>
#else
/// <summary>The [OperatorPerfFix] section of UserData/MelonPreferences.cfg.</summary>
#endif
internal static class Config
{
#if BEPINEX
    private static ConfigFile _cat = null!;

    internal static ConfigEntry<bool> MasterEnabled = null!, StrictRvaCheck = null!, TelemetryOnStart = null!;
    internal static ConfigEntry<bool> FixStaticShadowCasters = null!, EnableGrdOcclusionCulling = null!, GrdReinitialize = null!;
    internal static ConfigEntry<bool> ClampShadowQuality = null!, ClampLodBias = null!, ClampTerrainTessellation = null!, SuppressDlssgSpam = null!;
    internal static ConfigEntry<bool> FixAltTabPresentDeadlock = null!;
    internal static ConfigEntry<int> PresentWaitTimeoutMs = null!, HangLogHitchMs = null!, HangLogStallSeconds = null!;
    internal static ConfigEntry<bool> HangLogEnabled = null!;
    internal static ConfigEntry<string> StaticFixScenes = null!, StaticFixExtraExclusions = null!;
    internal static ConfigEntry<float> SceneApplyDelay = null!, StaticFixProbeSeconds = null!, StaticFixBudgetMs = null!;
    internal static ConfigEntry<float> MaxShadowDistance = null!, MaxLodBiasEntry = null!, FoliageDensityScaleEntry = null!;
    internal static ConfigEntry<int> MaxShadowQuality = null!, MaxSunShadowResolution = null!, MaxTerrainQuality = null!, DlssgFailureThreshold = null!;
    internal static ConfigEntry<bool> HdrpProfileOnStart = null!;
    private static ConfigEntry<string> _telemetryKey = null!, _hotfixKey = null!, _profileKey = null!, _profilePasses = null!;
    private static readonly Dictionary<string, ConfigEntry<string>> PassModes = new();
#else
    private static MelonPreferences_Category _cat = null!;

    internal static MelonPreferences_Entry<bool> MasterEnabled = null!, StrictRvaCheck = null!, TelemetryOnStart = null!;
    internal static MelonPreferences_Entry<bool> FixStaticShadowCasters = null!, EnableGrdOcclusionCulling = null!, GrdReinitialize = null!;
    internal static MelonPreferences_Entry<bool> ClampShadowQuality = null!, ClampLodBias = null!, ClampTerrainTessellation = null!, SuppressDlssgSpam = null!;
    internal static MelonPreferences_Entry<bool> FixAltTabPresentDeadlock = null!;
    internal static MelonPreferences_Entry<int> PresentWaitTimeoutMs = null!, HangLogHitchMs = null!, HangLogStallSeconds = null!;
    internal static MelonPreferences_Entry<bool> HangLogEnabled = null!;
    internal static MelonPreferences_Entry<string> StaticFixScenes = null!, StaticFixExtraExclusions = null!;
    internal static MelonPreferences_Entry<float> SceneApplyDelay = null!, StaticFixProbeSeconds = null!, StaticFixBudgetMs = null!;
    internal static MelonPreferences_Entry<float> MaxShadowDistance = null!, MaxLodBiasEntry = null!, FoliageDensityScaleEntry = null!;
    internal static MelonPreferences_Entry<int> MaxShadowQuality = null!, MaxSunShadowResolution = null!, MaxTerrainQuality = null!, DlssgFailureThreshold = null!;
    internal static MelonPreferences_Entry<bool> HdrpProfileOnStart = null!;
    private static MelonPreferences_Entry<string> _telemetryKey = null!, _hotfixKey = null!, _profileKey = null!, _profilePasses = null!;
    private static readonly Dictionary<string, MelonPreferences_Entry<string>> PassModes = new();
#endif

    internal static KeyCode TelemetryKey { get; private set; } = KeyCode.F10;
    internal static KeyCode HotfixKey { get; private set; } = KeyCode.F9;
    internal static KeyCode HdrpProfileKey { get; private set; } = KeyCode.F11;

    internal static int ShadowQualityCap => Math.Clamp(MaxShadowQuality.Value, 0, 4);
    internal static int TerrainQualityCap => Math.Clamp(MaxTerrainQuality.Value, 0, 4);
    internal static float LodBiasCap => Math.Clamp(MaxLodBiasEntry.Value, 0.5f, 2f);
    internal static float FoliageScale => Math.Clamp(FoliageDensityScaleEntry.Value, 0f, 1f);

#if BEPINEX
    internal static void Init(ConfigFile file)
    {
        _cat = file;
        _cat.SaveOnConfigSet = false;
#else
    internal static void Init()
    {
        _cat = MelonPreferences.CreateCategory("OperatorPerfFix", "OPERATOR Perf Fix");
#endif
        _telemetryKey = Add("TelemetryKey", "F10", "Key for toggling the telemetry overlay and CSV logging (UnityEngine.KeyCode name).");
        _hotfixKey = Add("HotfixKey", "F9", "Key for toggling all hotfixes. Enabling them reloads this file.");
        TelemetryOnStart = Add("TelemetryOnStart", false, "Enable telemetry when the game starts.");
        MasterEnabled = Add("MasterEnabled", true, "Enable the hotfixes when the game starts.");
        StrictRvaCheck = Add("StrictRvaCheck", true, "Skip hooks whose RVA differs from the verified value. Always skip shared RVAs.");
        SceneApplyDelay = Add("SceneApplyDelay", 3f, "Seconds to wait after the last scene load before applying the hotfixes.");

        FixAltTabPresentDeadlock = Add("FixAltTabPresentDeadlock", true, "Prevent an indefinite DX11 presentation wait after Alt-Tab. Restart the game after changing this setting.");
        PresentWaitTimeoutMs = Add("PresentWaitTimeoutMs", 1000, "Maximum presentation wait in milliseconds (100 to 10000). Restart the game after changing this setting.");

#if BEPINEX
        HangLogEnabled = Add("HangLog", false, "Log hitches and stalls to BepInEx/OperatorPerfFix/hang.log and write stack minidumps for stalls. Keep dumps private. Restart the game after changing this setting.");
#else
        HangLogEnabled = Add("HangLog", false, "Log hitches and stalls to UserData/OperatorPerfFix/hang.log and write stack minidumps for stalls. Keep dumps private. Restart the game after changing this setting.");
#endif
        HangLogHitchMs = Add("HangLogHitchMs", 250, "Frame duration threshold for logging hitches, in milliseconds. Set to 0 to log only stalls. Restart the game after changing this setting.");
        HangLogStallSeconds = Add("HangLogStallSeconds", 8, "Seconds without a frame before the logger writes a stall dump (3 to 120). Restart the game after changing this setting.");

        FixStaticShadowCasters = Add("FixStaticShadowCasters", true, "Mark stationary environment meshes as static shadow casters.");
        StaticFixScenes = Add("StaticFixScenes", "", "Comma-separated scene name fragments for the static shadow fix. Leave empty to include all scenes.");
        StaticFixExtraExclusions = Add("StaticFixExtraExclusions", "", "Comma-separated script class name fragments to exclude from the static shadow fix.");
        StaticFixProbeSeconds = Add("StaticFixProbeSeconds", 3f, "Seconds to watch for movement before marking a caster as static.");
        StaticFixBudgetMs = Add("StaticFixBudgetMs", 2f, "Minimum static shadow processing budget per frame in milliseconds. On slow frames the budget grows to 10% of the frame time.");

        EnableGrdOcclusionCulling = Add("EnableGrdOcclusionCulling", true, "Enable GPU Resident Drawer occlusion culling.");
        GrdReinitialize = Add("GrdReinitialize", true, "Reinitialize the GPU Resident Drawer to apply the setting. When disabled, the change may have no effect until the drawer is recreated.");

        ClampShadowQuality = Add("ClampShadowQuality", true, "Cap shadow quality, distance and sun shadow resolution at the values below. Saved game settings stay intact.");
        MaxShadowQuality = Add("MaxShadowQuality", 1, "Maximum shadow quality. 0 = off, 1 = two cascades, 2 or 3 = three cascades, 4 = four cascades.");
        MaxShadowDistance = Add("MaxShadowDistance", 150f, "Maximum shadow distance in meters. Set to 0 to use the game setting.");
        MaxSunShadowResolution = Add("MaxSunShadowResolution", 1024, "Maximum sun shadow resolution. Set to 0 to use the game setting.");

        ClampLodBias = Add("ClampLodBias", true, "Cap the level-of-detail bias (lodBias).");
        MaxLodBiasEntry = Add("MaxLodBias", 1.25f, "Maximum lodBias (0.5 to 2.0). Mesh detail levels 0 through 3 normally use 0.5, 0.75, 1.0 and 2.0.");

        ClampTerrainTessellation = Add("ClampTerrainTessellation", false, "Cap terrain quality to limit tessellation.");
        MaxTerrainQuality = Add("MaxTerrainQuality", 1, "Maximum terrain quality. Levels 0 and 1 use tessellation 0, level 2 uses 16, level 3 uses 35 and level 4 uses 64.");
        FoliageDensityScaleEntry = Add("FoliageDensityScale", 1f, "Foliage BRG density multiplier (0 to 1). Set to 1 to use the game setting.");

        SuppressDlssgSpam = Add("SuppressDlssgSpam", false, "Disable frame generation for this session after repeated DLSS-G setup failures.");
        DlssgFailureThreshold = Add("DlssgFailureThreshold", 200, "Number of DLSS-G setup failures that triggers disabling frame generation.");

        _profileKey = Add("HdrpProfileKey", "F11", "Key for toggling the HDRP performance profile. Each press reloads this file.");
        HdrpProfileOnStart = Add("HdrpProfileOnStart", false, "Enable the HDRP performance profile when the game starts.");
        _profilePasses = Add("HdrpProfilePasses", "VolumetricClouds, VolumetricFog, ContactShadows, ScreenSpaceReflection, ScreenSpaceGlobalIllumination, AmbientOcclusion, MicroShadows",
            "Comma-separated passes to disable with the performance profile. Use the names following Hdrp_ below.");
        foreach (var pass in HdrpPasses.All)
            PassModes[pass.Name] = Add("Hdrp_" + pass.Name, "Preserve", pass.Description + ". Preserve uses the game setting. ForceOff keeps the pass disabled.");

#if BEPINEX
        LegacySettings.Import(_cat, Log.Out);
        _cat.SaveOnConfigSet = true;
        _cat.Save();
        Validate();
#else
        Validate();
        _cat.SaveToFile(false);
#endif
    }

    internal static void Reload()
    {
#if BEPINEX
        _cat.Reload();
#else
        _cat.LoadFromFile(false);
#endif
        Validate();
    }

    internal static bool IsForcedOff(HdrpPasses.Pass pass) => Same(PassModes[pass.Name].Value, "ForceOff");

    internal static bool InProfile(HdrpPasses.Pass pass) => ProfileNames().Any(n => Same(n, pass.Name));

    private static string[] ProfileNames() => _profilePasses.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b, StringComparison.OrdinalIgnoreCase);

#if BEPINEX
    private static ConfigEntry<T> Add<T>(string id, T value, string description) =>
        _cat.Bind("OperatorPerfFix", id, value, description);
#else
    private static MelonPreferences_Entry<T> Add<T>(string id, T value, string description) =>
        _cat.CreateEntry(id, value, id, description, false, false, null);
#endif

    /// <summary>Warn about unrecognized settings.</summary>
    private static void Validate()
    {
        foreach (var entry in PassModes.Values)
            if (!Same(entry.Value, "ForceOff") && !Same(entry.Value, "Preserve"))
#if BEPINEX
                Log.Warn($"[Config] Unknown value '{entry.Value}' for {entry.Definition.Key}. Using Preserve.");
#else
                Log.Warn($"[Config] Unknown value '{entry.Value}' for {entry.Identifier}. Using Preserve.");
#endif
        foreach (var name in ProfileNames())
            if (!HdrpPasses.All.Any(p => Same(name, p.Name)))
                Log.Warn($"[Config] Ignoring unknown pass '{name}' in HdrpProfilePasses.");

        TelemetryKey = Parse(_telemetryKey, KeyCode.F10);
        HotfixKey = Parse(_hotfixKey, KeyCode.F9);
        HdrpProfileKey = Parse(_profileKey, KeyCode.F11);
    }

#if BEPINEX
    private static KeyCode Parse(ConfigEntry<string> entry, KeyCode fallback)
#else
    private static KeyCode Parse(MelonPreferences_Entry<string> entry, KeyCode fallback)
#endif
    {
        if (Enum.TryParse(entry.Value, true, out KeyCode key) && Enum.IsDefined(typeof(KeyCode), key))
            return key;
#if BEPINEX
        Log.Warn($"[Config] Unknown key '{entry.Value}' for {entry.Definition.Key}. Using {fallback}.");
#else
        Log.Warn($"[Config] Unknown key '{entry.Value}' for {entry.Identifier}. Using {fallback}.");
#endif
        return fallback;
    }
}
