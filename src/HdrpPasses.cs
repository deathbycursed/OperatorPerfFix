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
/// Disable costly HDRP passes individually using the camera FrameSettings bits that HDRP reads for each pass.
/// Volume priority does not affect these bits. Save and restore only the bits changed here.
/// </summary>
internal static class HdrpPasses
{
    internal sealed record Pass(string Name, string Code, string Description, FrameSettingsField[] Fields, Func<VolumeStack, bool> InUse);

    internal static readonly Pass[] All =
    {
        new("VolumetricClouds", "clouds", "Volumetric clouds", new[] { FrameSettingsField.VolumetricClouds },
            s => Get<VolumetricClouds>(s)?.enable.value == true),
        new("VolumetricFog", "fog", "Volumetric fog", new[] { FrameSettingsField.Volumetrics },
            s => Get<Fog>(s) is { } f && f.enabled.value && f.enableVolumetricFog.value),
        new("ContactShadows", "contact", "Contact shadows", new[] { FrameSettingsField.ContactShadows },
            s => Get<ContactShadows>(s)?.enable.value == true),
        new("ScreenSpaceReflection", "ssr", "Screen-space reflections (SSR)", new[] { FrameSettingsField.SSR, FrameSettingsField.TransparentSSR },
            s => Get<ScreenSpaceReflection>(s)?.enabled.value == true),
        new("ScreenSpaceGlobalIllumination", "ssgi", "Screen-space global illumination (SSGI), including HTraceSSGI", new[] { FrameSettingsField.SSGI },
            s => Get<GlobalIllumination>(s)?.enable.value == true || Find.All<HTraceSSGI>().Any(c => c.isActiveAndEnabled)),
        new("AmbientOcclusion", "ao", "Screen-space ambient occlusion (SSAO), including HTraceAO", new[] { FrameSettingsField.SSAO },
            s => Get<ScreenSpaceAmbientOcclusion>(s)?.intensity.value > 0f || Find.All<HTraceAO>().Any(c => c.isActiveAndEnabled)),
        new("SubsurfaceScattering", "sss", "Skin subsurface scattering (SSS)", new[] { FrameSettingsField.SubsurfaceScattering }, _ => true),
        new("MicroShadows", "micro", "Micro shadows", Array.Empty<FrameSettingsField>(),
            s => Get<MicroShadowing>(s)?.enable.value == true),
    };

    private sealed class CameraState
    {
        internal HDAdditionalCameraData Data = null!;
        internal bool OriginalCustom;
        internal BitArray128 OriginalMask;                       // Used only for cameras that had customRenderingSettings disabled.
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

    // Search the scene only when the active cameras change or the rescan interval elapses.
    private const float RescanSeconds = 10f;
    private static List<HDAdditionalCameraData> _cameraList = new();
    private static List<HTraceSSGI> _ssgiList = new();
    private static List<HTraceAO> _aoList = new();
    private static FrameSettingsField[] _fields = Array.Empty<FrameSettingsField>();
    private static float _rescanAt;
    private static long _cameraSet;

    /// <summary>Fingerprint the active camera set to detect changes such as a scope camera switching on or off.</summary>
    private static long CameraSet()
    {
        var cameras = Camera.allCameras;
        long hash = cameras.Length;
        for (int i = 0; i < cameras.Length; i++) hash = hash * 31 + cameras[i].GetInstanceID();
        return hash;
    }

    internal static bool ProfileOn { get; private set; }

    /// <summary>Passes currently disabled, for the overlay and CSV.</summary>
    internal static string Status => (_off.Length == 0 ? "none" : string.Join(",", _off.Select(p => p.Code))) + (ProfileOn ? " profile:on" : "");

    internal static void Init() => ProfileOn = Config.HdrpProfileOnStart.Value;

    internal static void ToggleProfile()
    {
        if (!Hotfixes.Active)
        {
            Log.Info($"[HDRP] Enable hotfixes with {Config.HotfixKey} before toggling the performance profile.");
            return;
        }
        Log.Try("[Config] Reload preferences", Config.Reload);
        ProfileOn = !ProfileOn;
        Apply();
    }

    internal static void Apply()
    {
        var wanted = Hotfixes.Active ? All.Where(p => Config.IsForcedOff(p) || (ProfileOn && Config.InProfile(p))).ToArray() : Array.Empty<Pass>();
        if (!wanted.SequenceEqual(_off))
        {
            // Record usage only for newly disabled passes, whose original state is still visible.
            var added = wanted.Except(_off).ToArray();
            if (added.Length > 0) Log.Try("[HDRP] Record pass usage", () => ReportInUse(added));
            Release();
            _off = wanted;
            Log.Info($"[HDRP] Disabled passes: {Status}");
        }
        _fields = _off.SelectMany(p => p.Fields).ToArray();
        _next = _rescanAt = 0f;
        _verifyAt = _off.Length > 0 ? Time.unscaledTime + 3f : -1f;
    }

    /// <summary>Restore the original camera and component settings.</summary>
    internal static void Release()
    {
        foreach (var state in Cameras.Values) Log.Try("[HDRP] Restore camera settings", () => Restore(state));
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
        _next = Time.unscaledTime + 0.5f; // Check for new cameras and reapply settings the game has reset.

        long set = CameraSet();
        if (set != _cameraSet || Time.unscaledTime >= _rescanAt)
        {
            _cameraSet = set;
            _rescanAt = Time.unscaledTime + RescanSeconds;
            _cameraList = Find.All<HDAdditionalCameraData>();
            _ssgiList = IsOff("ssgi") ? Find.All<HTraceSSGI>() : new();
            _aoList = IsOff("ao") ? Find.All<HTraceAO>() : new();
        }
        foreach (var data in _cameraList)
            if (data.m_CachedPtr != IntPtr.Zero) Enforce(data);
        DisableAll(_ssgiList);
        DisableAll(_aoList);
        if (IsOff("micro") && !MicroOff.Enabled && MainCamera.VolumesReady) MicroOff.Enable(OwnVolume<MicroShadowing>.Highest);

        if (_verifyAt < 0f || Time.unscaledTime < _verifyAt) return;
        if (Verify()) _verifyAt = -1f;
    }

    private static void Enforce(HDAdditionalCameraData data)
    {
        if (_fields.Length == 0) return;
        // A destroyed camera's address may be reused. Check the object as well.
        if (!Cameras.TryGetValue(data.m_CachedPtr, out var state) || state.Data.m_CachedPtr != data.m_CachedPtr)
        {
            var owner = Owner(data);
            state = new CameraState
            {
                Data = data,
                // If the game temporarily enabled custom settings to disable shadows, use its saved original value.
                OriginalCustom = owner?._shadowQualityOverrideActive == true ? owner._shadowQualityOriginalCustom : data.customRenderingSettings,
                OriginalMask = data.renderingPathCustomFrameSettingsOverrideMask.mask,
            };
            Cameras[data.m_CachedPtr] = state;
            if (!data.customRenderingSettings)
            {
                // Enabling custom settings would activate dormant overrides. Start with only our bits.
                data.renderingPathCustomFrameSettingsOverrideMask = default;
            }
        }

        var settings = data.m_RenderingPathCustomFrameSettings;
        var mask = data.renderingPathCustomFrameSettingsOverrideMask;
        bool dirty = !data.customRenderingSettings;
        foreach (var field in _fields)
        {
            int bit = (int)field;
            bool inMask = GetBit(mask.mask, bit), value = GetBit(settings.bitDatas, bit);
            if (state.Bits.ContainsKey(bit) && inMask && !value) continue;
            // Save the initial value or the game's latest change for restoration.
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
            // Preserve overrides the game added and restore the original dormant overrides.
            mask.mask.data1 |= state.OriginalMask.data1;
            mask.mask.data2 |= state.OriginalMask.data2;
            data.customRenderingSettings = false;
        }
        data.m_RenderingPathCustomFrameSettings = settings;
        data.renderingPathCustomFrameSettingsOverrideMask = mask;
        SyncGameSnapshot(data);
    }

    /// <summary>
    /// The game saves a copy of all camera settings when disabling shadows and compares it during restoration.
    /// Update the copy too so the game can complete its own restoration.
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

    private static void DisableAll<T>(List<T> effects) where T : Behaviour
    {
        foreach (var effect in effects)
        {
            if (effect.m_CachedPtr == IntPtr.Zero) continue;
            // Disable only running effects. Disabling an uninitialized effect can cause an exception when the game enables it later.
            if (!effect.isActiveAndEnabled) continue;
            effect.enabled = false;
            if (DisabledEffects.All(e => e.m_CachedPtr != effect.m_CachedPtr)) DisabledEffects.Add(effect);
        }
    }

    /// <summary>Report passes already inactive so their removal is not credited with a speedup.</summary>
    private static void ReportInUse(Pass[] passes)
    {
        if (!MainCamera.TryGet(out var camera, out var stack)) return;
        var bits = camera._frameSettings_k__BackingField.bitDatas;
        var used = passes.Where(p => p.Fields.All(f => GetBit(bits, (int)f) || f == FrameSettingsField.TransparentSSR) && p.InUse(stack)).ToArray();
        string List(IEnumerable<Pass> list) => string.Join(", ", list.Select(p => p.Code).DefaultIfEmpty("none"));
        Log.Info($"[HDRP] Active before disabling: {List(used)}. Already inactive (no performance gain): {List(passes.Except(used))}.");
    }

    /// <summary>Check the final frame settings the camera used for rendering.</summary>
    private static bool Verify()
    {
        if (!MainCamera.TryGet(out var camera, out _)) return false;
        var bits = camera._frameSettings_k__BackingField.bitDatas;
        var alive = _off.Where(p => p.Fields.Any(f => GetBit(bits, (int)f))).Select(p => p.Code).ToArray();
        if (alive.Length == 0) Log.Info($"[HDRP] Verified disabled on the main camera: {Status}");
        else Log.Warn($"[HDRP] Still active on the main camera: {string.Join(", ", alive)}");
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
