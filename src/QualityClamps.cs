using System;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;

namespace OperatorPerfFix;

/// <summary>
/// 게임이 품질 값을 적용하는 마지막 단계에서 상한을 건다. 저장 단계는 건드리지 않으므로 사용자의 게임 설정은 그대로 남는다.
/// 요청값을 기억해 두었다가 핫픽스를 끄면 되돌린다.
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

    /// <summary>현재 Active 상태와 설정에 맞춰 모든 값을 다시 적용한다. 끌 때도 같은 경로로 원래 값이 돌아온다.</summary>
    internal static void Reapply()
    {
        Log.Try("그림자 단계 적용", ReapplyShadow);
        Log.Try("태양 그림자 해상도 적용", () =>
        {
            foreach (var sun in Find.All<DirectionalLightResolution>())
            {
                if (ShadowOn) ClampSun(sun);
                else if (!Hotfixes.Active) sun.SetShadowResolution(); // 게임이 저장된 설정으로 다시 계산한다
            }
        });
        Log.Try("LOD 적용", () =>
        {
            foreach (var cam in Find.All<CameraSettings>())
            {
                if (cam.cameraData == null) continue;
                if (LodOn) ClampLod(cam);
                else if (!Hotfixes.Active) cam.SetMaxLod();
            }
        });
        Log.Try("수풀 밀도 적용", ReapplyFoliage);
        Log.Try("지형 단계 적용", () =>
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
        Log.Info($"[그림자] 단계 {current} -> {value} (사용자 설정 {_shadowRequested})");
    }

    private static void ReapplyFoliage()
    {
        var manager = GameManager.instance;
        var group = manager == null ? null : manager.TerrainDetailsPrototypeGroup;
        if (group == null) return;
        // 훅이 아직 불리지 않았다면 현재 밀도가 게임의 원래 값이다.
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

    /// <summary>컴파일러가 SetVideoShadowQuality 호출을 인라인했을 때를 대비한 두 번째 확인.</summary>
    private static void MenuShadowPostfix(int __result) => Log.Try("ApplyShadowQuality 후처리", () =>
    {
        _shadowRequested = Math.Clamp(__result, 0, 4);
        if (ShadowOn && OnDemandShadowMapUpdate.VideoShadowQuality > Config.ShadowQualityCap) ReapplyShadow();
        Log.Info($"[그림자] 메뉴 요청 {_shadowRequested}, 실제 적용 {OnDemandShadowMapUpdate.VideoShadowQuality}");
    });

    private static void SunPostfix(DirectionalLightResolution __instance) => Log.Try("태양 해상도 훅", () => ClampSun(__instance));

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

    private static void LodPostfix(CameraSettings __instance) => Log.Try("LOD 훅", () => ClampLod(__instance));

    /// <summary>HDRP는 카메라의 FrameSettings로 lodBias를 정하므로 QualitySettings만 바꾸면 효과가 없다.</summary>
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

    private static void FoliagePostfix(GameManager __instance, int __0) => Log.Try("수풀 훅", () =>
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
