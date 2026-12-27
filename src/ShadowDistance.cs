using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace OperatorPerfFix;

/// <summary>
/// HDRP 그림자 거리의 상한. 맵에 있는 모든 Volume의 값을 상한 이하로 낮추므로 우선순위와 관계없이 듣고,
/// 실내처럼 원래 더 짧은 구역은 그대로 둔다. 늦게 나타난 Volume도 1초마다 찾아 처리한다.
/// 결과는 카메라가 실제로 쓰는 값으로 확인한다.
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
    private static float _next, _lastReported;
    private static int _misses;

    /// <summary>카메라에서 읽은 값이 상한 이하인 것을 확인했는지.</summary>
    internal static bool Verified { get; private set; }

    internal static void Begin()
    {
        _active = Hotfixes.Active && Config.ClampShadowQuality.Value && Config.MaxShadowDistance.Value > 0f;
        if (!_active) { Restore(); return; }
        Own.Disable();
        Verified = false;
        _next = 0f;
        _lastReported = float.NaN;
        _misses = 0;
    }

    internal static void Restore()
    {
        _active = Verified = false;
        Own.Disable();
        foreach (var c in Clamps.Values)
        {
            // 그 사이 게임이 값을 바꿨다면 게임의 값을 존중한다.
            if (c.Settings.m_CachedPtr != IntPtr.Zero && c.Settings.maxShadowDistance.value == c.Applied)
                c.Settings.maxShadowDistance.value = c.Original;
        }
        if (Clamps.Count > 0) Log.Info($"[그림자] Volume {Clamps.Count}개의 거리를 원래 값으로 되돌렸다.");
        Clamps.Clear();
    }

    internal static void Update()
    {
        if (!_active || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        float cap = Config.MaxShadowDistance.Value;
        int changed = ClampVolumes(cap);
        float actual = ReadEffective();
        if (float.IsNaN(actual)) return; // 로딩 중이라 카메라가 없다. 다음 주기에 다시 본다.

        Verified = actual <= cap;
        if (Verified)
        {
            _misses = 0;
            if (actual != _lastReported) Log.Info($"[그림자] 카메라의 실제 거리 {actual:0} m 확인 (상한 {cap:0} m, 낮춘 Volume {Clamps.Count}개)");
            _lastReported = actual;
            return;
        }

        // 방금 낮춘 값은 다음 렌더에서 반영된다. 바꾼 것이 없는데도 길면 Volume 밖의 기본값이 원인이다.
        if (changed > 0) return;
        _misses++;
        if (_misses == 2)
        {
            Own.Enable(OwnVolume<HDShadowSettings>.Lowest).maxShadowDistance.value = cap;
            Log.Info($"[그림자] 맵의 Volume이 거리를 정하지 않아 기본값 {actual:0} m가 쓰인다. 기본값 자리에 {cap:0} m를 넣는다.");
        }
        else if (_misses == 5)
        {
            Own.Enable(OwnVolume<HDShadowSettings>.Highest).maxShadowDistance.value = cap;
            Log.Warn($"[그림자] 거리가 아직 {actual:0} m라서 가장 높은 우선순위로 {cap:0} m를 강제한다.");
        }
        else if (_misses == 8)
        {
            Log.Warn($"[그림자] 거리 상한이 듣지 않는다. 실제 {actual:0} m, 상한 {cap:0} m.");
        }
    }

    /// <summary>메인 카메라가 마지막 렌더에서 쓴 HDRP 그림자 거리. 모르면 NaN.</summary>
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
            // 엔진과 같은 규칙: 인스턴스 프로파일이 있으면 그것을, 없으면 공유 프로파일을 쓴다.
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
                // 상한을 더 낮춘 경우라면 지금 값은 우리가 넣은 것이므로 처음 기억한 값을 유지한다.
                float original = Clamps.TryGetValue(settings.m_CachedPtr, out var known) && known.Applied == value ? known.Original : value;
                Clamps[settings.m_CachedPtr] = new Clamp { Settings = settings, Original = original, Applied = cap };
                parameter.value = cap;
                changed++;
                Log.Info($"[그림자] Volume '{volume.name}' (우선순위 {volume.priority:0}): {value:0} m -> {cap:0} m");
            }
        }
        return changed;
    }
}
