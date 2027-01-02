using System;
using System.IO;
using HarmonyLib;
#if !BEPINEX
using Il2Cpp;
#endif
using UnityEngine;
using UnityEngine.Rendering;

namespace OperatorPerfFix;

/// <summary>
/// ToggleOcclusionCullingGPURD changes only the HDRP asset. The active GPU Resident Drawer keeps the value it read at startup.
/// ReinitializeIfNeeded is a no-op in player builds, so call Reinitialize to apply the change.
/// </summary>
internal static class GrdOcclusion
{
    private const string ToggleKey = "GameManager.ToggleOcclusionCullingGPURD";
    private const string ReinitKey = "GPUResidentDrawer.Reinitialize";

    private static string _flagPath = "";
    private static bool _blocked, _changed, _pending;
    private static float _nextTry, _giveUpAt, _clearFlagAt = -1f;

    /// <summary>Short status code for the overlay and CSV.</summary>
    internal static string Status { get; private set; } = "wait";

    internal static void Init(string dataDir)
    {
        _flagPath = Path.Combine(dataDir, "grd_reinit_in_progress.flag");
        RvaGuard.Check(ToggleKey, AccessTools.Method(typeof(GameManager), nameof(GameManager.ToggleOcclusionCullingGPURD)));
        RvaGuard.Check(ReinitKey, AccessTools.Method(typeof(GPUResidentDrawer), nameof(GPUResidentDrawer.Reinitialize)));
        if (!File.Exists(_flagPath)) return;
        _blocked = true;
        Status = "blocked-after-crash";
        Log.Warn($"[GRD] The previous session ended just after reinitialization. Skipping it this session. Delete {_flagPath} to retry.");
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
        if (!Log.Try("[GRD] Enable occlusion culling", () => Enable(manager))) Status = "error";
    }

    private static void Enable(GameManager manager)
    {
        if (!GPUResidentDrawer.IsInitialized())
        {
            Status = "grd-inactive";
            Log.Warn("[GRD] GPU Resident Drawer is inactive. Skipping occlusion culling.");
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
            Log.Warn("[GRD] Updated the occlusion setting. Culling remains inactive until the drawer is reinitialized.");
            return;
        }

        Reinitialize();
        if (GPUResidentDrawer.IsInitialized() && GPUResidentDrawer.IsInstanceOcclusionCullingEnabled())
        {
            Status = "on";
            Log.Info("[GRD] Verified that occlusion culling is active after reinitialization.");
            return;
        }
        Log.Warn("[GRD] Occlusion culling is still inactive after reinitialization. Restoring the original setting.");
        Restore();
        Status = "failed-reverted";
        _blocked = true;
    }

    internal static void Restore()
    {
        _pending = false;
        if (!_changed) return;
        Log.Try("[GRD] Restore occlusion culling", () =>
        {
            var manager = GameManager.instance;
            if (manager == null) return;
            manager.ToggleOcclusionCullingGPURD(false);
            _changed = false;
            if (Config.GrdReinitialize.Value && RvaGuard.Check(ReinitKey, null)) Reinitialize();
            Status = "off";
        });
    }

    /// <summary>Leave a marker in case of a native crash. Remove it if the game is still running ten seconds later.</summary>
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
        Log.Try("[GRD] Remove reinitialization marker", () => File.Delete(_flagPath));
    }
}
