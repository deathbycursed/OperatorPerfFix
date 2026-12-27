using System;
using System.IO;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;
using UnityEngine.Rendering;

namespace OperatorPerfFix;

/// <summary>
/// ToggleOcclusionCullingGPURD는 HDRP 에셋 값만 바꾼다. 실행 중인 GPU Resident Drawer는 만들어질 때 읽은 값을 계속 쓰고
/// 플레이어 빌드의 ReinitializeIfNeeded는 빈 함수라서, Reinitialize까지 불러야 실제로 켜진다.
/// </summary>
internal static class GrdOcclusion
{
    private const string ToggleKey = "GameManager.ToggleOcclusionCullingGPURD";
    private const string ReinitKey = "GPUResidentDrawer.Reinitialize";

    private static string _flagPath = "";
    private static bool _blocked, _changed, _pending;
    private static float _nextTry, _giveUpAt, _clearFlagAt = -1f;

    /// <summary>오버레이와 CSV에 쓰는 짧은 상태 코드.</summary>
    internal static string Status { get; private set; } = "wait";

    internal static void Init(string dataDir)
    {
        _flagPath = Path.Combine(dataDir, "grd_reinit_in_progress.flag");
        RvaGuard.Check(ToggleKey, AccessTools.Method(typeof(GameManager), nameof(GameManager.ToggleOcclusionCullingGPURD)));
        RvaGuard.Check(ReinitKey, AccessTools.Method(typeof(GPUResidentDrawer), nameof(GPUResidentDrawer.Reinitialize)));
        if (!File.Exists(_flagPath)) return;
        _blocked = true;
        Status = "blocked-after-crash";
        Log.Warn($"[GRD] 지난 실행이 GRD 재초기화 직후 끝나서 이 기능을 건너뛴다. 다시 시도하려면 {_flagPath} 파일을 지운다.");
    }

    internal static void Begin()
    {
        _pending = !_blocked && Config.EnableGrdOcclusionCulling.Value;
        _nextTry = 0f;
        _giveUpAt = Time.unscaledTime + 120f;
        if (!Config.EnableGrdOcclusionCulling.Value) Status = "off";
    }

    internal static void Update()
    {
        float now = Time.unscaledTime;
        if (_clearFlagAt > 0f && now > _clearFlagAt) ClearFlag();
        if (!_pending || now < _nextTry) return;
        _nextTry = now + 1f;
        var manager = GameManager.instance;
        if (manager == null)
        {
            if (now > _giveUpAt) { _pending = false; Status = "no-manager"; }
            return;
        }
        _pending = false;
        if (!Log.Try("GRD 오클루전 켜기", () => Enable(manager))) Status = "error";
    }

    private static void Enable(GameManager manager)
    {
        if (!GPUResidentDrawer.IsInitialized())
        {
            Status = "grd-inactive";
            Log.Warn("[GRD] GPU Resident Drawer가 동작하고 있지 않아 건너뛴다.");
            return;
        }
        if (GPUResidentDrawer.IsInstanceOcclusionCullingEnabled())
        {
            Status = "on";
            return;
        }
        if (!RvaGuard.Check(ToggleKey, null)) { Status = "rva-reject"; return; }

        manager.ToggleOcclusionCullingGPURD(true);
        _changed = true;
        if (!Config.GrdReinitialize.Value || !RvaGuard.Check(ReinitKey, null))
        {
            Status = "asset-only";
            Log.Warn("[GRD] 오클루전 설정값만 바꿨다. 재초기화를 하지 않아 실제로는 꺼져 있다.");
            return;
        }

        Reinitialize();
        if (GPUResidentDrawer.IsInitialized() && GPUResidentDrawer.IsInstanceOcclusionCullingEnabled())
        {
            Status = "on";
            Log.Info("[GRD] 오클루전 컬링 켜짐 (재초기화 후 상태 확인됨)");
            return;
        }
        Log.Warn("[GRD] 재초기화 뒤에도 오클루전이 켜지지 않아 원래 설정으로 되돌린다.");
        Restore();
        Status = "failed-reverted";
        _blocked = true;
    }

    internal static void Restore()
    {
        _pending = false;
        if (!_changed) return;
        Log.Try("GRD 오클루전 되돌리기", () =>
        {
            var manager = GameManager.instance;
            if (manager == null) return;
            manager.ToggleOcclusionCullingGPURD(false);
            _changed = false;
            if (Config.GrdReinitialize.Value && RvaGuard.Check(ReinitKey, null)) Reinitialize();
            Status = "off";
        });
    }

    /// <summary>네이티브 크래시는 catch로 잡을 수 없으므로 표시 파일을 남기고, 10초 뒤에도 살아 있으면 지운다.</summary>
    private static void Reinitialize()
    {
        File.WriteAllText(_flagPath, DateTime.Now.ToString("O"));
        _clearFlagAt = Time.unscaledTime + 10f;
        GPUResidentDrawer.Reinitialize();
    }

    internal static void ClearFlag()
    {
        if (_clearFlagAt < 0f) return;
        _clearFlagAt = -1f;
        Log.Try("GRD 표시 파일 삭제", () => File.Delete(_flagPath));
    }
}
