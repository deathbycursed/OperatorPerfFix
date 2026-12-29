using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace OperatorPerfFix;

/// <summary>Read main camera state once HDRP is ready.</summary>
internal static class MainCamera
{
    private static bool _allowed;

    internal static void Init() =>
        _allowed = RvaGuard.Check("VolumeManager.get_instance", AccessTools.PropertyGetter(typeof(VolumeManager), nameof(VolumeManager.instance)))
                 & RvaGuard.Check("HDCamera.GetOrCreate", AccessTools.Method(typeof(HDCamera), nameof(HDCamera.GetOrCreate), new[] { typeof(Camera), typeof(int) }))
                 & RvaGuard.Check("HDCamera.get_volumeStack", AccessTools.PropertyGetter(typeof(HDCamera), nameof(HDCamera.volumeStack)));

    /// <summary>Reading volumeStack can throw during startup or while the render pipeline is rebuilding.</summary>
    internal static bool VolumesReady
    {
        get
        {
            if (!_allowed) return false;
            // Read the field directly because the isInitialized getter shares native code with six other methods.
            var manager = VolumeManager.instance;
            return manager != null && manager._isInitialized_k__BackingField;
        }
    }

    internal static bool TryGet(out HDCamera camera, out VolumeStack stack)
    {
        camera = null!;
        stack = null!;
        if (!VolumesReady) return false;
        var main = Camera.main;
        if (main == null || !main.isActiveAndEnabled) return false;
        camera = HDCamera.GetOrCreate(main, 0);
        if (camera is null) return false;
        stack = camera.volumeStack;
        return stack is not null;
    }

    /// <summary>Choose a layer visible to the camera for the mod's volume.</summary>
    internal static int VolumeLayer()
    {
        var main = Camera.main;
        var data = main == null ? null : main.GetComponent(Il2CppInterop.Runtime.Il2CppType.Of<HDAdditionalCameraData>())?.TryCast<HDAdditionalCameraData>();
        uint mask = data == null ? 1u : (uint)data.volumeLayerMask.value;
        return mask == 0 ? 0 : System.Numerics.BitOperations.TrailingZeroCount(mask);
    }
}
