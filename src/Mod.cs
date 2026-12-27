using System;
using System.IO;
using Il2Cpp;
using MelonLoader;
using MelonLoader.Utils;
using OperatorPerfFix;
using UnityEngine;
using UnityEngine.InputSystem;

[assembly: MelonInfo(typeof(PerfFixMod), "OperatorPerfFix", "0.2.1", "deathbycursed")]
[assembly: MelonGame("VECTOR INTERACTIVE", "OPERATOR")]
[assembly: HarmonyDontPatchAll]

namespace OperatorPerfFix;

/// <summary>핫픽스 전체의 켜짐 상태와 적용 순서를 관리한다.</summary>
internal static class Hotfixes
{
    private static float _applyAt = -1f;

    internal static bool Active { get; private set; }

    internal static void Init() => Active = Config.MasterEnabled.Value;

    internal static void Schedule()
    {
        // 씬 여러 개가 이어서 로드되면 마지막 로드를 기준으로 한 번만 적용한다.
        if (Active) _applyAt = Time.unscaledTime + Math.Clamp(Config.SceneApplyDelay.Value, 0f, 60f);
    }

    internal static void Toggle()
    {
        if (Active)
        {
            Active = false;
            _applyAt = -1f;
            Log.Try("HDRP 패스 되돌리기", HdrpPasses.Release);
            Log.Try("그림자 거리 되돌리기", ShadowDistance.Restore);
            QualityClamps.Reapply();
            GrdOcclusion.Restore();
            StaticShadowFix.Restore();
            Log.Info("[핫픽스] 꺼짐. 원래 값으로 되돌린다.");
            return;
        }
        Log.Try("설정 다시 읽기", Config.Reload);
        Active = true;
        Apply();
    }

    internal static void Update()
    {
        if (_applyAt >= 0f && Time.unscaledTime >= _applyAt) Apply();
        Log.Try("GRD 갱신", GrdOcclusion.Update);
        Log.Try("그림자 거리 갱신", ShadowDistance.Update);
        Log.Try("HDRP 패스 갱신", HdrpPasses.Update);
        StaticShadowFix.Update();
    }

    private static void Apply()
    {
        _applyAt = -1f;
        QualityClamps.Reapply();
        Log.Try("그림자 거리 준비", ShadowDistance.Begin);
        Log.Try("HDRP 패스 적용", HdrpPasses.Apply);
        GrdOcclusion.Begin();
        if (!Log.Try("정적 그림자 준비", StaticShadowFix.Begin)) return;
        Log.Info($"[핫픽스] 적용. 게임 요청값: {QualityClamps.Requested}");
    }

    internal static string Summary()
    {
        string present = $"present:{PresentWaitFix.Status}";
        if (!Active) return $"Hotfix OFF | {present}";
        return $"Hotfix ON | static:{StaticShadowFix.Status} grd:{GrdOcclusion.Status} " +
               $"shadow:{(Config.ClampShadowQuality.Value ? "<=" + Config.ShadowQualityCap : "off")}{(ShadowDistance.Verified ? "+dist" : "")} " +
               $"lod:{(Config.ClampLodBias.Value ? "<=" + Config.LodBiasCap.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "off")} " +
               $"terrain:{(Config.ClampTerrainTessellation.Value ? "<=" + Config.TerrainQualityCap : "off")} " +
               $"foliage:x{Config.FoliageScale.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} {present} hdrp:{HdrpPasses.Status}";
    }
}

public sealed class PerfFixMod : MelonMod
{
    private bool _useInputSystem;

    public override void OnInitializeMelon()
    {
        Log.Out = LoggerInstance;
        Config.Init();
        Log.Try("Alt-Tab 멈춤 방지", PresentWaitFix.Init);
        Hotfixes.Init();
        HdrpPasses.Init();
        string dataDir = Path.Combine(MelonEnvironment.UserDataDirectory, "OperatorPerfFix");
        Directory.CreateDirectory(dataDir);
        Telemetry.Init(dataDir);
        Log.Try("품질 훅 설치", () => QualityClamps.Install(HarmonyInstance));
        Log.Try("메인 카메라 준비", MainCamera.Init);
        Log.Try("GRD 준비", () => GrdOcclusion.Init(dataDir));
        Log.Info($"[RVA] 통과 {RvaGuard.Passed}, 건너뜀 {RvaGuard.Rejected} (StrictRvaCheck={Config.StrictRvaCheck.Value})");
        Log.Info($"{Config.TelemetryKey}: 텔레메트리, {Config.HdrpProfileKey}: HDRP 성능 프로파일, {Config.HotfixKey}: 핫픽스 (현재 {(Hotfixes.Active ? "켜짐" : "꺼짐")})");
    }

    public override void OnLateInitializeMelon()
    {
        Log.Try("DLSS-G 감시 준비", DlssgMonitor.Init);
        if (Config.TelemetryOnStart.Value) Log.Try("텔레메트리 시작", Telemetry.Toggle);
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName) => Hotfixes.Schedule();

    public override void OnUpdate()
    {
        if (KeyPressed(Config.TelemetryKey)) Log.Try("텔레메트리 전환", Telemetry.Toggle);
        if (KeyPressed(Config.HotfixKey)) Log.Try("핫픽스 전환", Hotfixes.Toggle);
        if (KeyPressed(Config.HdrpProfileKey)) Log.Try("HDRP 프로파일 전환", HdrpPasses.ToggleProfile);
        Hotfixes.Update();
        Log.Try("DLSS-G 감시", DlssgMonitor.Update);
        Log.Try("텔레메트리 갱신", Telemetry.Update);
    }

    public override void OnGUI() => Log.Try("오버레이", Telemetry.Draw);

    public override void OnApplicationQuit()
    {
        GrdOcclusion.ClearFlag();
        Telemetry.Stop();
    }

    public override void OnDeinitializeMelon() => Log.Try("Alt-Tab 멈춤 방지 되돌리기", PresentWaitFix.Restore);

    private bool KeyPressed(KeyCode key) => RawKeyPressed(key) && !InputBlocked();

    private bool RawKeyPressed(KeyCode key)
    {
        if (!_useInputSystem)
        {
            try { return Input.GetKeyDown(key); }
            catch (Exception e)
            {
                _useInputSystem = true;
                Log.Warn($"기본 Input을 쓸 수 없어 Input System으로 바꾼다: {e.Message}");
            }
        }
        var keyboard = Keyboard.current;
        return keyboard != null && Enum.TryParse(key.ToString(), out Key mapped) && keyboard[mapped].wasPressedThisFrame;
    }

    private static bool InputBlocked()
    {
        try { return InputLayer.InputDisabled || InputLayer.TypingText(); }
        catch (Exception e)
        {
            // 메뉴 초기화 전에는 TypingText가 쓰는 목록이 없어 예외가 난다. 그때는 입력 중일 수 없다.
            Log.Once("입력 상태 확인", e);
            return false;
        }
    }
}
