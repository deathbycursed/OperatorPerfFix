using System;
using System.Collections.Generic;
using System.Diagnostics;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace OperatorPerfFix;

/// <summary>
/// Cap HDRP shadow distance in each map volume, independent of volume priority.
/// Preserve shorter distances, such as indoor settings. Rescan periodically or when the effective distance exceeds the cap or is unavailable.
/// Verify the effective distance on the camera.
/// </summary>
internal static class ShadowDistance
{
    private sealed class Clamp
    {
        internal HDShadowSettings Settings = null!;
        internal float Original, Applied;
    }

    private static readonly Dictionary<IntPtr, Clamp> Clamps = new();
    private static readonly List<IntPtr> Dead = new();
    private static readonly OwnVolume<HDShadowSettings> Own = new("ShadowDistance", s => s.maxShadowDistance.overrideState = true);

    private static bool _active;
    private static float _next, _lastReported, _scanAt;
    private static int _misses;

    /// <summary>True once the camera's effective distance is at or below the cap.</summary>
    internal static bool Verified { get; private set; }

    internal static void Begin()
    {
        _active = Hotfixes.Active && Config.ClampShadowQuality.Value && Config.MaxShadowDistance.Value > 0f;
        if (!_active) { Restore(); return; }
        Own.Disable();
        Verified = false;
        _next = _scanAt = 0f;
        _lastReported = float.NaN;
        _misses = 0;
    }

    private static double _slowest;

    internal static void Restore()
    {
        _active = Verified = false;
        Own.Disable();
        foreach (var c in Clamps.Values)
        {
            // Preserve changes made by the game since the cap was applied.
            if (c.Settings.m_CachedPtr != IntPtr.Zero && c.Settings.maxShadowDistance.value == c.Applied)
                c.Settings.maxShadowDistance.value = c.Original;
        }
        if (Clamps.Count > 0) Log.Info($"[Shadow] Restored shadow distances for {Clamps.Count} volumes.");
        Clamps.Clear();
    }

    internal static void Update()
    {
        if (!_active || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        float cap = Config.MaxShadowDistance.Value;
        float actual = ReadEffective();
        // Rescan volumes when the distance exceeds the cap, is unavailable, or ten seconds have elapsed.
        int changed = 0;
        if (!(actual <= cap) || Time.unscaledTime >= _scanAt)
        {
            _scanAt = Time.unscaledTime + 10f;
            long started = Stopwatch.GetTimestamp();
            changed = ClampVolumes(cap);
            double ms = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            if (ms > _slowest * 1.5)
            {
                _slowest = ms;
                Log.Info($"[Shadow] Volume scan took {ms:0.0} ms.");
            }
        }
        if (float.IsNaN(actual)) return; // No camera during loading. Retry on the next update.

        Verified = actual <= cap;
        if (Verified)
        {
            _misses = 0;
            if (actual != _lastReported) Log.Info($"[Shadow] Verified camera distance {actual:0} m (cap {cap:0} m, {Clamps.Count} volumes clamped).");
            _lastReported = actual;
            return;
        }

        // Changes take effect on the next render. If no volume changed, the default distance may exceed the cap.
        if (changed > 0) return;
        _misses++;
        if (_misses == 2)
        {
            Own.Enable(OwnVolume<HDShadowSettings>.Lowest).maxShadowDistance.value = cap;
            Log.Info($"[Shadow] Map volumes use the default distance of {actual:0} m. Applying {cap:0} m as the default.");
        }
        else if (_misses == 5)
        {
            Own.Enable(OwnVolume<HDShadowSettings>.Highest).maxShadowDistance.value = cap;
            Log.Warn($"[Shadow] Distance is still {actual:0} m. Forcing {cap:0} m at the highest priority.");
        }
        else if (_misses == 8)
        {
            Log.Warn($"[Shadow] Camera distance {actual:0} m still exceeds the {cap:0} m cap.");
        }
    }

    /// <summary>HDRP shadow distance used in the main camera's last render, or NaN if unavailable.</summary>
    internal static float ReadEffective()
    {
        if (!MainCamera.TryGet(out _, out var stack)) return float.NaN;
        var shadows = stack.GetComponent(Il2CppType.Of<HDShadowSettings>())?.TryCast<HDShadowSettings>();
        return shadows == null ? float.NaN : shadows.maxShadowDistance.value;
    }

    private static int ClampVolumes(float cap)
    {
        foreach (var (key, c) in Clamps)
            if (c.Settings.m_CachedPtr == IntPtr.Zero) Dead.Add(key);
        foreach (var key in Dead) Clamps.Remove(key);
        Dead.Clear();

        int changed = 0;
        foreach (var volume in Find.All<Volume>())
        {
            // Follow the engine's profile selection. Prefer the instance profile and fall back to the shared profile.
            var profile = volume.m_InternalProfile;
            if (profile == null) profile = volume.sharedProfile;
            if (profile == null) continue;
            var components = profile.components;
            for (int i = 0; i < components.Count; i++)
            {
                var settings = components[i]?.TryCast<HDShadowSettings>();
                if (settings == null) continue;
                var parameter = settings.maxShadowDistance;
                float value = parameter.value;
                if (value <= cap) continue;
                // When lowering the cap again, retain the original value saved on the first change.
                float original = Clamps.TryGetValue(settings.m_CachedPtr, out var known) && known.Applied == value ? known.Original : value;
                Clamps[settings.m_CachedPtr] = new Clamp { Settings = settings, Original = original, Applied = cap };
                parameter.value = cap;
                changed++;
                Log.Info($"[Shadow] Volume '{volume.name}' (priority {volume.priority:0}): {value:0} m -> {cap:0} m");
            }
        }
        return changed;
    }
}
