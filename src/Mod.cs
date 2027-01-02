using System;
using System.IO;
using Il2Cpp;
using MelonLoader;
using MelonLoader.Utils;
using OperatorPerfFix;
using UnityEngine;
using UnityEngine.InputSystem;

[assembly: MelonInfo(typeof(PerfFixMod), "OperatorPerfFix", "0.2.4", "deathbycursed")]
[assembly: MelonGame("VECTOR INTERACTIVE", "OPERATOR")]
[assembly: HarmonyDontPatchAll]

namespace OperatorPerfFix;

/// <summary>Manage the hotfix state and the order in which fixes are applied.</summary>
internal static class Hotfixes
{
    private static float _applyAt = -1f;

    internal static bool Active { get; private set; }

    internal static void Init() => Active = Config.MasterEnabled.Value;

    internal static void Schedule()
    {
        // For consecutive scene loads, apply the fixes once after the last load.
        if (Active) _applyAt = Time.unscaledTime + Math.Clamp(Config.SceneApplyDelay.Value, 0f, 60f);
    }

    internal static void Toggle()
    {
        if (Active)
        {
            Active = false;
            _applyAt = -1f;
            Log.Try("[HDRP] Restore passes", HdrpPasses.Release);
            Log.Try("[Shadow] Restore shadow distance", ShadowDistance.Restore);
            QualityClamps.Reapply();
            GrdOcclusion.Restore();
            StaticShadowFix.Restore();
            Log.Info("[Hotfix] Disabled. Restoring original settings.");
            return;
        }
        Log.Try("[Config] Reload preferences", Config.Reload);
        Active = true;
        Apply();
    }

    internal static void Update()
    {
        if (_applyAt >= 0f && Time.unscaledTime >= _applyAt) Apply();
        Log.Try("[GRD] Update occlusion culling", GrdOcclusion.Update);
        Log.Try("[Shadow] Update shadow distance", ShadowDistance.Update);
        Log.Try("[HDRP] Update passes", HdrpPasses.Update);
        StaticShadowFix.Update();
    }

    private static void Apply()
    {
        _applyAt = -1f;
        QualityClamps.Reapply();
        Log.Try("[Shadow] Initialize shadow distance", ShadowDistance.Begin);
        Log.Try("[HDRP] Apply passes", HdrpPasses.Apply);
        GrdOcclusion.Begin();
        if (!Log.Try("[StaticShadow] Initialize caster scan", StaticShadowFix.Begin)) return;
        Log.Info($"[Hotfix] Applied. Settings requested by the game: {QualityClamps.Requested}");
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
    private HangLog? _hangLog;

    public override void OnInitializeMelon()
    {
        Log.Out = LoggerInstance;
        Config.Init();
        Log.Try("[PresentWait] Initialize Alt-Tab fix", PresentWaitFix.Init);
        Hotfixes.Init();
        string dataDir = Path.Combine(MelonEnvironment.UserDataDirectory, "OperatorPerfFix");
        Directory.CreateDirectory(dataDir);
        Telemetry.Init(dataDir);
        if (Config.HangLogEnabled.Value)
            Log.Try("[HangLog] Start logger", () => _hangLog = new HangLog(dataDir, Math.Clamp(Config.HangLogHitchMs.Value, 0, 10000), Math.Clamp(Config.HangLogStallSeconds.Value, 3, 120) * 1000, 3));
        Log.Try("[HDRP] Install camera hook", () => HdrpPasses.Init(HarmonyInstance));
        Log.Try("[Patch] Install quality hooks", () => QualityClamps.Install(HarmonyInstance));
        Log.Try("[HDRP] Initialize main camera", MainCamera.Init);
        Log.Try("[GRD] Initialize occlusion culling", () => GrdOcclusion.Init(dataDir));
        Log.Info($"[RVA] Passed {RvaGuard.Passed}, skipped {RvaGuard.Rejected} (StrictRvaCheck={Config.StrictRvaCheck.Value})");
        Log.Info($"[Hotfix] {Config.TelemetryKey}: telemetry, {Config.HdrpProfileKey}: HDRP profile, {Config.HotfixKey}: hotfixes (currently {(Hotfixes.Active ? "on" : "off")})");
    }

    public override void OnLateInitializeMelon()
    {
        Log.Try("[DLSS-G] Initialize monitor", DlssgMonitor.Init);
        if (Config.TelemetryOnStart.Value) Log.Try("[Telemetry] Start telemetry", Telemetry.Toggle);
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        _hangLog?.Scene(sceneName);
        Hotfixes.Schedule();
    }

    public override void OnUpdate()
    {
        _hangLog?.Beat();
        if (KeyPressed(Config.TelemetryKey)) Log.Try("[Telemetry] Toggle telemetry", Telemetry.Toggle);
        if (KeyPressed(Config.HotfixKey)) Log.Try("[Hotfix] Toggle hotfixes", Hotfixes.Toggle);
        if (KeyPressed(Config.HdrpProfileKey)) Log.Try("[HDRP] Toggle performance profile", HdrpPasses.ToggleProfile);
        Hotfixes.Update();
        Log.Try("[DLSS-G] Monitor setup failures", DlssgMonitor.Update);
        Log.Try("[Telemetry] Update telemetry", Telemetry.Update);
    }

    public override void OnGUI() => Log.Try("[Telemetry] Draw overlay", Telemetry.Draw);

    public override void OnApplicationQuit()
    {
        _hangLog?.Dispose();
        _hangLog = null;
        GrdOcclusion.ClearFlag();
        Telemetry.Stop();
    }

    public override void OnDeinitializeMelon() => Log.Try("[PresentWait] Restore original wait", PresentWaitFix.Restore);

    private bool KeyPressed(KeyCode key) => RawKeyPressed(key) && !InputBlocked();

    private bool RawKeyPressed(KeyCode key)
    {
        if (!_useInputSystem)
        {
            try { return Input.GetKeyDown(key); }
            catch (Exception e)
            {
                _useInputSystem = true;
                Log.Warn($"[Input] Switching to the Input System because legacy input is unavailable: {e.Message}");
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
            // Before the menu initializes, the list used by TypingText is unavailable and the user cannot be typing.
            Log.Once("[Input] Check text entry state", e);
            return false;
        }
    }
}
