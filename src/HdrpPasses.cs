using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppHTraceSSGI.Scripts;
using Il2CppInterop.Runtime;
using Il2CppIPGames.HTraceAO.Runtime.HDRP;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using CameraSettings = Il2Cpp.CameraSettings;

namespace OperatorPerfFix;

/// <summary>
/// GPU 비용이 큰 HDRP 패스를 하나씩 끈다. HDRP가 패스마다 확인하는 카메라 FrameSettings 비트를 쓰므로
/// Volume 우선순위의 영향을 받지 않는다. 바꾸는 비트의 원래 값만 기억했다가 그 비트만 되돌린다.
/// </summary>
internal static class HdrpPasses
{
    internal sealed record Pass(string Name, string Code, string Description, FrameSettingsField[] Fields, Func<VolumeStack, bool> InUse);

    internal static readonly Pass[] All =
    {
        new("VolumetricClouds", "clouds", "볼류메트릭 구름", new[] { FrameSettingsField.VolumetricClouds },
            s => Get<VolumetricClouds>(s)?.enable.value == true),
        new("VolumetricFog", "fog", "볼류메트릭 안개", new[] { FrameSettingsField.Volumetrics },
            s => Get<Fog>(s) is { } f && f.enabled.value && f.enableVolumetricFog.value),
        new("ContactShadows", "contact", "컨택트 섀도우", new[] { FrameSettingsField.ContactShadows },
            s => Get<ContactShadows>(s)?.enable.value == true),
        new("ScreenSpaceReflection", "ssr", "화면 공간 반사(SSR)", new[] { FrameSettingsField.SSR, FrameSettingsField.TransparentSSR },
            s => Get<ScreenSpaceReflection>(s)?.enabled.value == true),
        new("ScreenSpaceGlobalIllumination", "ssgi", "화면 공간 전역 조명(SSGI). HTraceSSGI도 함께 끈다", new[] { FrameSettingsField.SSGI },
            s => Get<GlobalIllumination>(s)?.enable.value == true || Find.All<HTraceSSGI>().Any(c => c.isActiveAndEnabled)),
        new("AmbientOcclusion", "ao", "주변 차폐(SSAO). 게임이 쓰는 HTraceAO도 함께 끈다", new[] { FrameSettingsField.SSAO },
            s => Get<ScreenSpaceAmbientOcclusion>(s)?.intensity.value > 0f || Find.All<HTraceAO>().Any(c => c.isActiveAndEnabled)),
        new("SubsurfaceScattering", "sss", "피부 표면하 산란(SSS)", new[] { FrameSettingsField.SubsurfaceScattering }, _ => true),
        new("MicroShadows", "micro", "마이크로 섀도우", Array.Empty<FrameSettingsField>(),
            s => Get<MicroShadowing>(s)?.enable.value == true),
    };

    private sealed class CameraState
    {
        internal HDAdditionalCameraData Data = null!;
        internal bool OriginalCustom;
        internal BitArray128 OriginalMask;                       // customRenderingSettings가 꺼져 있던 카메라에서만 쓴다
        internal readonly Dictionary<int, (bool Mask, bool Value)> Bits = new();
    }

    private static readonly Dictionary<IntPtr, CameraState> Cameras = new();
    private static readonly List<Behaviour> DisabledEffects = new();
    private static readonly OwnVolume<MicroShadowing> MicroOff = new("MicroShadows", s =>
    {
        s.enable.overrideState = true;
        s.enable.value = false;
    });

    private static Pass[] _off = Array.Empty<Pass>();
    private static float _next, _verifyAt = -1f;

    internal static bool ProfileOn { get; private set; }

    /// <summary>오버레이와 CSV에 쓰는, 지금 꺼 둔 패스 목록.</summary>
    internal static string Status => (_off.Length == 0 ? "none" : string.Join(",", _off.Select(p => p.Code))) + (ProfileOn ? " profile:on" : "");

    internal static void Init() => ProfileOn = Config.HdrpProfileOnStart.Value;

    internal static void ToggleProfile()
    {
        if (!Hotfixes.Active)
        {
            Log.Info($"[HDRP] 핫픽스가 꺼져 있어 성능 프로파일을 바꾸지 않는다. {Config.HotfixKey}를 먼저 누른다.");
            return;
        }
        Log.Try("설정 다시 읽기", Config.Reload);
        ProfileOn = !ProfileOn;
        Apply();
    }

    internal static void Apply()
    {
        var wanted = Hotfixes.Active ? All.Where(p => Config.IsForcedOff(p) || (ProfileOn && Config.InProfile(p))).ToArray() : Array.Empty<Pass>();
        if (!wanted.SequenceEqual(_off))
        {
            // 이미 꺼 둔 패스는 원래 상태를 알 수 없으므로 새로 끄는 것만 기록한다.
            var added = wanted.Except(_off).ToArray();
            if (added.Length > 0) Log.Try("HDRP 패스 사용 여부 기록", () => ReportInUse(added));
            Release();
            _off = wanted;
            Log.Info($"[HDRP] 끈 패스: {Status}");
        }
        _next = 0f;
        _verifyAt = _off.Length > 0 ? Time.unscaledTime + 3f : -1f;
    }

    /// <summary>모든 카메라와 컴포넌트를 원래 상태로 되돌린다.</summary>
    internal static void Release()
    {
        foreach (var state in Cameras.Values) Log.Try("카메라 설정 되돌리기", () => Restore(state));
        Cameras.Clear();
        foreach (var effect in DisabledEffects)
            if (effect.m_CachedPtr != IntPtr.Zero) effect.enabled = true;
        DisabledEffects.Clear();
        MicroOff.Disable();
        _off = Array.Empty<Pass>();
        _verifyAt = -1f;
    }

    internal static void Update()
    {
        if (_off.Length == 0 || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 0.5f; // 조준경처럼 나중에 생기는 카메라와 게임이 다시 켠 값을 따라잡는다.

        foreach (var data in Find.All<HDAdditionalCameraData>()) Enforce(data);
        if (IsOff("ssgi")) DisableAll<HTraceSSGI>();
        if (IsOff("ao")) DisableAll<HTraceAO>();
        if (IsOff("micro") && !MicroOff.Enabled && MainCamera.VolumesReady) MicroOff.Enable(OwnVolume<MicroShadowing>.Highest);

        if (_verifyAt < 0f || Time.unscaledTime < _verifyAt) return;
        if (Verify()) _verifyAt = -1f;
    }

    private static void Enforce(HDAdditionalCameraData data)
    {
        var fields = _off.SelectMany(p => p.Fields);
        if (!fields.Any()) return;
        // 없어진 카메라의 주소가 다시 쓰일 수 있으므로 같은 객체인지도 본다.
        if (!Cameras.TryGetValue(data.m_CachedPtr, out var state) || state.Data.m_CachedPtr != data.m_CachedPtr)
        {
            var owner = Owner(data);
            state = new CameraState
            {
                Data = data,
                // 게임이 그림자를 끄려고 임시로 켠 상태라면 게임이 기억해 둔 원래 값을 쓴다.
                OriginalCustom = owner?._shadowQualityOverrideActive == true ? owner._shadowQualityOriginalCustom : data.customRenderingSettings,
                OriginalMask = data.renderingPathCustomFrameSettingsOverrideMask.mask,
            };
            Cameras[data.m_CachedPtr] = state;
            if (!data.customRenderingSettings)
            {
                // 꺼져 있던 사용자 설정을 켜면 쓰이지 않던 다른 항목까지 살아나므로 우리 비트만 남긴다.
                data.renderingPathCustomFrameSettingsOverrideMask = default;
            }
        }

        var settings = data.m_RenderingPathCustomFrameSettings;
        var mask = data.renderingPathCustomFrameSettingsOverrideMask;
        bool dirty = !data.customRenderingSettings;
        foreach (var field in fields)
        {
            int bit = (int)field;
            bool inMask = GetBit(mask.mask, bit), value = GetBit(settings.bitDatas, bit);
            if (state.Bits.ContainsKey(bit) && inMask && !value) continue;
            // 처음 보거나 그 사이 게임이 바꾼 값이다. 되돌릴 때 이 값을 쓴다.
            state.Bits[bit] = (inMask, value);
            SetBit(ref mask.mask, bit, true);
            SetBit(ref settings.bitDatas, bit, false);
            dirty = true;
        }
        if (!dirty) return;
        data.m_RenderingPathCustomFrameSettings = settings;
        data.renderingPathCustomFrameSettingsOverrideMask = mask;
        data.customRenderingSettings = true;
        SyncGameSnapshot(data);
    }

    private static void Restore(CameraState state)
    {
        var data = state.Data;
        if (data.m_CachedPtr == IntPtr.Zero) return;
        var settings = data.m_RenderingPathCustomFrameSettings;
        var mask = data.renderingPathCustomFrameSettingsOverrideMask;
        foreach (var (bit, original) in state.Bits)
        {
            SetBit(ref mask.mask, bit, original.Mask);
            SetBit(ref settings.bitDatas, bit, original.Value);
        }
        bool gameOverride = Owner(data)?._shadowQualityOverrideActive == true;
        if (!state.OriginalCustom && !gameOverride)
        {
            // 게임이 그 사이 추가한 항목은 남기고, 비워 두었던 원래 항목을 되살린다.
            mask.mask.data1 |= state.OriginalMask.data1;
            mask.mask.data2 |= state.OriginalMask.data2;
            data.customRenderingSettings = false;
        }
        data.m_RenderingPathCustomFrameSettings = settings;
        data.renderingPathCustomFrameSettingsOverrideMask = mask;
        SyncGameSnapshot(data);
    }

    /// <summary>
    /// 게임은 그림자를 끌 때 카메라 설정 전체를 복사해 두고, 되돌릴 때 그대로인지 비교한다.
    /// 우리가 바꾼 값을 복사본에도 넣지 않으면 게임이 자기 설정을 끝까지 되돌리지 못한다.
    /// </summary>
    internal static void SyncGameSnapshot(HDAdditionalCameraData data)
    {
        var owner = Owner(data);
        if (owner is null || !owner._shadowQualityOverrideActive) return;
        owner._shadowQualityAppliedSettings = data.m_RenderingPathCustomFrameSettings;
        owner._shadowQualityAppliedMask = data.renderingPathCustomFrameSettingsOverrideMask;
    }

    private static CameraSettings? Owner(HDAdditionalCameraData data)
    {
        var owner = data.GetComponent(Il2CppType.Of<CameraSettings>())?.TryCast<CameraSettings>();
        return owner == null ? null : owner;
    }

    private static void DisableAll<T>() where T : Behaviour
    {
        foreach (var effect in Find.All<T>())
        {
            // 한 번도 켜지지 않은 것을 끄면 게임이 나중에 켤 때 초기화가 빠져 예외가 난다. 실제로 도는 것만 끈다.
            if (!effect.isActiveAndEnabled) continue;
            effect.enabled = false;
            if (DisabledEffects.All(e => e.m_CachedPtr != effect.m_CachedPtr)) DisabledEffects.Add(effect);
        }
    }

    /// <summary>원래 꺼져 있던 패스는 꺼도 빨라지지 않는다. 결과를 잘못 읽지 않도록 미리 알려 준다.</summary>
    private static void ReportInUse(Pass[] passes)
    {
        if (!MainCamera.TryGet(out var camera, out var stack)) return;
        var bits = camera._frameSettings_k__BackingField.bitDatas;
        var used = passes.Where(p => p.Fields.All(f => GetBit(bits, (int)f) || f == FrameSettingsField.TransparentSSR) && p.InUse(stack)).ToArray();
        string List(IEnumerable<Pass> list) => string.Join(", ", list.Select(p => p.Code).DefaultIfEmpty("없음"));
        Log.Info($"[HDRP] 끄기 전에 쓰이던 패스: {List(used)} / 원래 안 쓰이던 패스(효과 없음): {List(passes.Except(used))}");
    }

    /// <summary>카메라가 실제 렌더에 쓴 최종 설정에서 비트가 꺼졌는지 확인한다.</summary>
    private static bool Verify()
    {
        if (!MainCamera.TryGet(out var camera, out _)) return false;
        var bits = camera._frameSettings_k__BackingField.bitDatas;
        var alive = _off.Where(p => p.Fields.Any(f => GetBit(bits, (int)f))).Select(p => p.Code).ToArray();
        if (alive.Length == 0) Log.Info($"[HDRP] 메인 카메라에서 꺼진 것을 확인했다: {Status}");
        else Log.Warn($"[HDRP] 메인 카메라에서 아직 켜져 있다: {string.Join(", ", alive)}");
        return true;
    }

    private static bool IsOff(string code) => _off.Any(p => p.Code == code);

    private static T? Get<T>(VolumeStack stack) where T : VolumeComponent => stack.GetComponent(Il2CppType.Of<T>())?.TryCast<T>();

    internal static bool GetBit(BitArray128 bits, int index) =>
        ((index < 64 ? bits.data1 : bits.data2) >> (index & 63) & 1UL) != 0;

    internal static void SetBit(ref BitArray128 bits, int index, bool on)
    {
        ulong flag = 1UL << (index & 63);
        if (index < 64) bits.data1 = on ? bits.data1 | flag : bits.data1 & ~flag;
        else bits.data2 = on ? bits.data2 | flag : bits.data2 & ~flag;
    }
}
