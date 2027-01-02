using System;
using System.Reflection;
using HarmonyLib;
#if !BEPINEX
using Il2Cpp;
#endif
using UnityEngine;

namespace OperatorPerfFix;

/// <summary>
/// Apply caps when the game applies quality settings, leaving the player's saved preferences intact.
/// Remember requested values so they can be restored when the hotfix is disabled.
/// </summary>
internal static class QualityClamps
{
    private static int _shadowRequested = -1, _terrainRequested = -1, _foliageRequested = -1;
    private static float _foliageBase = -1f;
    private static bool _internalCall;

    internal static int ShadowRequested => _shadowRequested;

    private static bool ShadowOn => Hotfixes.Active && Config.ClampShadowQuality.Value;
    private static bool LodOn => Hotfixes.Active && Config.ClampLodBias.Value;
    private static bool TerrainOn => Hotfixes.Active && Config.ClampTerrainTessellation.Value;
    private static bool FoliageOn => Hotfixes.Active && Config.FoliageScale < 1f;

    internal static void Install(HarmonyLib.Harmony h)
    {
        RvaGuard.Patch(h, "OnDemandShadowMapUpdate.SetVideoShadowQuality",
            AccessTools.Method(typeof(OnDemandShadowMapUpdate), nameof(OnDemandShadowMapUpdate.SetVideoShadowQuality)), prefix: Own(nameof(ShadowPrefix)));
        RvaGuard.Patch(h, "PlayMenu.ApplyShadowQuality",
            AccessTools.Method(typeof(PlayMenu), nameof(PlayMenu.ApplyShadowQuality)), postfix: Own(nameof(MenuShadowPostfix)));
        RvaGuard.Patch(h, "DirectionalLightResolution.SetShadowResolution",
            AccessTools.Method(typeof(DirectionalLightResolution), nameof(DirectionalLightResolution.SetShadowResolution)), postfix: Own(nameof(SunPostfix)));
        RvaGuard.Patch(h, "CameraSettings.SetMaxLod",
            AccessTools.Method(typeof(CameraSettings), nameof(CameraSettings.SetMaxLod)), postfix: Own(nameof(LodPostfix)));
        RvaGuard.Patch(h, "GameManager.ApplyFoliageQuality",
            AccessTools.Method(typeof(GameManager), nameof(GameManager.ApplyFoliageQuality)), postfix: Own(nameof(FoliagePostfix)));
        RvaGuard.Patch(h, "TerrainQualitySwitch.SetTerrainQuality",
            AccessTools.Method(typeof(TerrainQualitySwitch), nameof(TerrainQualitySwitch.SetTerrainQuality)), prefix: Own(nameof(TerrainPrefix)));
    }

    /// <summary>Reapply the current caps or restore original values when hotfixes are disabled.</summary>
    internal static void Reapply()
    {
        Log.Try("[Shadow] Apply shadow quality", ReapplyShadow);
        Log.Try("[Shadow] Apply sun shadow resolution", () =>
        {
            foreach (var sun in Find.All<DirectionalLightResolution>())
            {
                if (ShadowOn) ClampSun(sun);
                else if (!Hotfixes.Active) sun.SetShadowResolution(); // Let the game recalculate from its saved settings.
            }
        });
        Log.Try("[Hotfix] Apply LOD bias", () =>
        {
            foreach (var cam in Find.All<CameraSettings>())
            {
                if (cam.cameraData == null) continue;
                if (LodOn) ClampLod(cam);
                else if (!Hotfixes.Active) cam.SetMaxLod();
            }
        });
        Log.Try("[Hotfix] Apply foliage density", ReapplyFoliage);
        Log.Try("[Hotfix] Apply terrain quality", () =>
        {
            if (_terrainRequested < 0 || (Hotfixes.Active && !TerrainOn)) return;
            int value = TerrainOn ? Math.Min(_terrainRequested, Config.TerrainQualityCap) : _terrainRequested;
            Internal(() => TerrainQualitySwitch.SetAllTerrainQuality(value));
        });
    }

    private static void ReapplyShadow()
    {
        int current = OnDemandShadowMapUpdate.VideoShadowQuality;
        if (_shadowRequested < 0) _shadowRequested = current;
        int value = ShadowOn ? Math.Min(_shadowRequested, Config.ShadowQualityCap) : _shadowRequested;
        if (value == current) return;
        Internal(() => OnDemandShadowMapUpdate.SetVideoShadowQuality(value));
        foreach (var cam in Find.All<CameraSettings>()) cam.UpdateShadowsQuality();
        Log.Info($"[Shadow] Quality {current} -> {value} (player setting {_shadowRequested})");
    }

    private static void ReapplyFoliage()
    {
        var manager = GameManager.instance;
        var group = manager == null ? null : manager.TerrainDetailsPrototypeGroup;
        if (group == null) return;
        // Before the first hook invocation, the current density is the game's original value.
        if (_foliageBase < 0f) _foliageBase = group.density;
        float target = FoliageOn ? _foliageBase * Config.FoliageScale : _foliageBase;
        if (Math.Abs(group.density - target) > 0.0001f) group.SetDensity(target);
    }

    private static void Internal(Action action)
    {
        _internalCall = true;
        try { action(); }
        finally { _internalCall = false; }
    }

    private static MethodInfo Own(string name) => AccessTools.Method(typeof(QualityClamps), name);

    private static void ShadowPrefix(ref int __0)
    {
        if (_internalCall) return;
        _shadowRequested = Math.Clamp(__0, 0, 4);
        if (ShadowOn) __0 = Math.Min(_shadowRequested, Config.ShadowQualityCap);
    }

    /// <summary>Check again in case the compiler inlined the call to SetVideoShadowQuality.</summary>
    private static void MenuShadowPostfix(int __result) => Log.Try("[Shadow] ApplyShadowQuality postfix", () =>
    {
        _shadowRequested = Math.Clamp(__result, 0, 4);
        if (ShadowOn && OnDemandShadowMapUpdate.VideoShadowQuality > Config.ShadowQualityCap) ReapplyShadow();
        Log.Info($"[Shadow] Menu requested {_shadowRequested}, applied {OnDemandShadowMapUpdate.VideoShadowQuality}");
    });

    private static void SunPostfix(DirectionalLightResolution __instance) => Log.Try("[Shadow] Sun resolution hook", () => ClampSun(__instance));

    private static void ClampSun(DirectionalLightResolution sun)
    {
        int cap = Config.MaxSunShadowResolution.Value;
        if (!ShadowOn || cap <= 0) return;
        var light = sun.dirlightData;
        if (light == null) return;
        cap = Math.Clamp(cap, 256, 4096);
        var setting = light.shadowResolution;
        if (setting.useOverride && setting.@override > cap) light.SetShadowResolution(cap);
    }

    private static void LodPostfix(CameraSettings __instance) => Log.Try("[Hotfix] LOD bias hook", () => ClampLod(__instance));

    /// <summary>HDRP reads lodBias from camera FrameSettings. Changing QualitySettings alone has no effect.</summary>
    private static void ClampLod(CameraSettings cam)
    {
        if (!LodOn) return;
        float cap = Config.LodBiasCap;
        var data = cam.cameraData;
        if (data != null)
        {
            var settings = data.m_RenderingPathCustomFrameSettings;
            if (settings.lodBias > cap)
            {
                settings.lodBias = cap;
                data.m_RenderingPathCustomFrameSettings = settings;
                HdrpPasses.SyncGameSnapshot(data);
            }
        }
        if (QualitySettings.lodBias > cap) QualitySettings.lodBias = cap;
    }

    private static void FoliagePostfix(GameManager __instance, int __0) => Log.Try("[Hotfix] Foliage density hook", () =>
    {
        _foliageRequested = __0;
        var group = __instance.TerrainDetailsPrototypeGroup;
        if (group == null) return;
        _foliageBase = group.density;
        if (FoliageOn) group.SetDensity(_foliageBase * Config.FoliageScale);
    });

    private static void TerrainPrefix(ref int __0)
    {
        if (_internalCall) return;
        _terrainRequested = Math.Clamp(__0, 0, 4);
        if (TerrainOn) __0 = Math.Min(_terrainRequested, Config.TerrainQualityCap);
    }

    internal static string Requested => $"shadow {_shadowRequested} terrain {_terrainRequested} foliage {_foliageRequested}";
}
