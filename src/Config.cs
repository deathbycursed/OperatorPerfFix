using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using UnityEngine;

namespace OperatorPerfFix;

/// <summary>UserData/MelonPreferences.cfg의 [OperatorPerfFix] 항목.</summary>
internal static class Config
{
    private static MelonPreferences_Category _cat = null!;

    internal static MelonPreferences_Entry<bool> MasterEnabled = null!, StrictRvaCheck = null!, TelemetryOnStart = null!;
    internal static MelonPreferences_Entry<bool> FixStaticShadowCasters = null!, EnableGrdOcclusionCulling = null!, GrdReinitialize = null!;
    internal static MelonPreferences_Entry<bool> ClampShadowQuality = null!, ClampLodBias = null!, ClampTerrainTessellation = null!, SuppressDlssgSpam = null!;
    internal static MelonPreferences_Entry<bool> FixAltTabPresentDeadlock = null!;
    internal static MelonPreferences_Entry<int> PresentWaitTimeoutMs = null!;
    internal static MelonPreferences_Entry<string> StaticFixScenes = null!, StaticFixExtraExclusions = null!;
    internal static MelonPreferences_Entry<float> SceneApplyDelay = null!, StaticFixProbeSeconds = null!, StaticFixBudgetMs = null!;
    internal static MelonPreferences_Entry<float> MaxShadowDistance = null!, MaxLodBiasEntry = null!, FoliageDensityScaleEntry = null!;
    internal static MelonPreferences_Entry<int> MaxShadowQuality = null!, MaxSunShadowResolution = null!, MaxTerrainQuality = null!, DlssgFailureThreshold = null!;
    internal static MelonPreferences_Entry<bool> HdrpProfileOnStart = null!;
    private static MelonPreferences_Entry<string> _telemetryKey = null!, _hotfixKey = null!, _profileKey = null!, _profilePasses = null!;
    private static readonly Dictionary<string, MelonPreferences_Entry<string>> PassModes = new();

    internal static KeyCode TelemetryKey { get; private set; } = KeyCode.F10;
    internal static KeyCode HotfixKey { get; private set; } = KeyCode.F9;
    internal static KeyCode HdrpProfileKey { get; private set; } = KeyCode.F11;

    internal static int ShadowQualityCap => Math.Clamp(MaxShadowQuality.Value, 0, 4);
    internal static int TerrainQualityCap => Math.Clamp(MaxTerrainQuality.Value, 0, 4);
    internal static float LodBiasCap => Math.Clamp(MaxLodBiasEntry.Value, 0.5f, 2f);
    internal static float FoliageScale => Math.Clamp(FoliageDensityScaleEntry.Value, 0f, 1f);

    internal static void Init()
    {
        _cat = MelonPreferences.CreateCategory("OperatorPerfFix", "OPERATOR Perf Fix");
        _telemetryKey = Add("TelemetryKey", "F10", "텔레메트리 오버레이와 CSV 기록을 켜고 끄는 키 (UnityEngine.KeyCode 이름)");
        _hotfixKey = Add("HotfixKey", "F9", "핫픽스 전체를 켜고 끄는 키. 켤 때 이 파일을 다시 읽는다");
        TelemetryOnStart = Add("TelemetryOnStart", false, "게임 시작과 함께 텔레메트리를 켠다");
        MasterEnabled = Add("MasterEnabled", true, "시작할 때 핫픽스를 켠 상태로 둔다");
        StrictRvaCheck = Add("StrictRvaCheck", true, "실제 RVA가 검증된 값과 다르면 패치하지 않는다. 공유 RVA는 이 값과 관계없이 항상 건너뛴다");
        SceneApplyDelay = Add("SceneApplyDelay", 3f, "마지막 씬 로드 뒤 핫픽스를 적용하기까지 기다리는 시간(초)");

        FixAltTabPresentDeadlock = Add("FixAltTabPresentDeadlock", true, "Alt-Tab 뒤 화면 출력을 무한정 기다리다 멈추는 것을 막는다(DX11). 바꾸면 게임을 다시 켜야 한다");
        PresentWaitTimeoutMs = Add("PresentWaitTimeoutMs", 1000, "화면 출력을 기다리는 최대 시간(ms, 100~10000). 바꾸면 게임을 다시 켜야 한다");

        FixStaticShadowCasters = Add("FixStaticShadowCasters", true, "움직이지 않는 환경 메시를 정적 그림자 캐스터로 표시한다");
        StaticFixScenes = Add("StaticFixScenes", "", "정적 그림자 보정을 적용할 씬 이름 일부(쉼표 구분). 비우면 모든 씬");
        StaticFixExtraExclusions = Add("StaticFixExtraExclusions", "", "보정에서 추가로 제외할 스크립트 클래스 이름 일부(쉼표 구분)");
        StaticFixProbeSeconds = Add("StaticFixProbeSeconds", 3f, "보정 전에 물체가 움직이는지 지켜보는 시간(초)");
        StaticFixBudgetMs = Add("StaticFixBudgetMs", 2f, "보정 작업에 프레임당 쓰는 최소 시간(ms). 느린 프레임에서는 프레임 시간의 10%까지 쓴다");

        EnableGrdOcclusionCulling = Add("EnableGrdOcclusionCulling", true, "GPU Resident Drawer 오클루전 컬링을 켠다");
        GrdReinitialize = Add("GrdReinitialize", true, "설정을 실제로 반영하려고 GPU Resident Drawer를 다시 만든다. 끄면 설정값만 바뀌고 효과가 없을 수 있다");

        ClampShadowQuality = Add("ClampShadowQuality", true, "아래 세 값으로 그림자 상한을 건다. 저장된 게임 설정은 바꾸지 않는다");
        MaxShadowQuality = Add("MaxShadowQuality", 1, "그림자 단계 상한. 0=꺼짐, 1=2캐스케이드, 2~3=3캐스케이드, 4=4캐스케이드");
        MaxShadowDistance = Add("MaxShadowDistance", 150f, "그림자 거리 상한(m). 0이면 건드리지 않는다");
        MaxSunShadowResolution = Add("MaxSunShadowResolution", 1024, "태양 그림자 해상도 상한. 0이면 건드리지 않는다");

        ClampLodBias = Add("ClampLodBias", true, "lodBias에 상한을 건다");
        MaxLodBiasEntry = Add("MaxLodBias", 1.25f, "lodBias 상한 (0.5~2.0). 게임 값은 메시 디테일 0/1/2/3에서 0.5/0.75/1.0/2.0");

        ClampTerrainTessellation = Add("ClampTerrainTessellation", false, "지형 단계에 상한을 건다");
        MaxTerrainQuality = Add("MaxTerrainQuality", 1, "지형 단계 상한. 0~1=테셀레이션 0, 2=16, 3=35, 4=64");
        FoliageDensityScaleEntry = Add("FoliageDensityScale", 1f, "수풀 BRG 밀도 배율 (0~1). 1이면 건드리지 않는다");

        SuppressDlssgSpam = Add("SuppressDlssgSpam", false, "DLSS-G 설정 실패가 계속되면 이번 세션의 프레임 생성을 끈다");
        DlssgFailureThreshold = Add("DlssgFailureThreshold", 200, "프레임 생성을 끄기까지 허용할 실패 횟수");

        _profileKey = Add("HdrpProfileKey", "F11", "HDRP 성능 프로파일을 켜고 끄는 키. 누를 때마다 이 파일을 다시 읽는다");
        HdrpProfileOnStart = Add("HdrpProfileOnStart", false, "게임 시작과 함께 HDRP 성능 프로파일을 켠다");
        _profilePasses = Add("HdrpProfilePasses", "VolumetricClouds, VolumetricFog, ContactShadows, ScreenSpaceReflection, ScreenSpaceGlobalIllumination, AmbientOcclusion, MicroShadows",
            "성능 프로파일이 끄는 패스(쉼표 구분). 아래 Hdrp_ 뒤의 이름을 쓴다");
        foreach (var pass in HdrpPasses.All)
            PassModes[pass.Name] = Add("Hdrp_" + pass.Name, "Preserve", pass.Description + ". Preserve=게임 설정대로, ForceOff=항상 끔");

        Validate();
        _cat.SaveToFile(false);
    }

    internal static void Reload()
    {
        _cat.LoadFromFile(false);
        Validate();
    }

    internal static bool IsForcedOff(HdrpPasses.Pass pass) => Same(PassModes[pass.Name].Value, "ForceOff");

    internal static bool InProfile(HdrpPasses.Pass pass) => ProfileNames().Any(n => Same(n, pass.Name));

    private static string[] ProfileNames() => _profilePasses.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b, StringComparison.OrdinalIgnoreCase);

    private static MelonPreferences_Entry<T> Add<T>(string id, T value, string description) =>
        _cat.CreateEntry(id, value, id, description, false, false, null);

    /// <summary>오타는 조용히 무시하지 않고 알려 준다.</summary>
    private static void Validate()
    {
        foreach (var entry in PassModes.Values)
            if (!Same(entry.Value, "ForceOff") && !Same(entry.Value, "Preserve"))
                Log.Warn($"{entry.Identifier}='{entry.Value}'는 알 수 없는 값이라 Preserve로 본다.");
        foreach (var name in ProfileNames())
            if (!HdrpPasses.All.Any(p => Same(name, p.Name)))
                Log.Warn($"HdrpProfilePasses의 '{name}'은 알 수 없는 패스라서 무시한다.");

        TelemetryKey = Parse(_telemetryKey, KeyCode.F10);
        HotfixKey = Parse(_hotfixKey, KeyCode.F9);
        HdrpProfileKey = Parse(_profileKey, KeyCode.F11);
    }

    private static KeyCode Parse(MelonPreferences_Entry<string> entry, KeyCode fallback)
    {
        if (Enum.TryParse(entry.Value, true, out KeyCode key) && Enum.IsDefined(typeof(KeyCode), key))
            return key;
        Log.Warn($"{entry.Identifier}='{entry.Value}'는 알 수 없는 키라서 {fallback}을 쓴다.");
        return fallback;
    }
}
