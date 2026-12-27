using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace OperatorPerfFix;

/// <summary>메인 카메라의 HDRP 상태를 읽는다. HDRP가 준비되기 전에는 아무것도 부르지 않는다.</summary>
internal static class MainCamera
{
    private static bool _allowed;

    internal static void Init() =>
        _allowed = RvaGuard.Check("VolumeManager.get_instance", AccessTools.PropertyGetter(typeof(VolumeManager), nameof(VolumeManager.instance)))
                 & RvaGuard.Check("HDCamera.GetOrCreate", AccessTools.Method(typeof(HDCamera), nameof(HDCamera.GetOrCreate), new[] { typeof(Camera), typeof(int) }))
                 & RvaGuard.Check("HDCamera.get_volumeStack", AccessTools.PropertyGetter(typeof(HDCamera), nameof(HDCamera.volumeStack)));

    /// <summary>부팅 초기나 렌더 파이프라인을 다시 만드는 동안에는 volumeStack을 읽으면 예외가 난다.</summary>
    internal static bool VolumesReady
    {
        get
        {
            if (!_allowed) return false;
            // isInitialized 접근자는 다른 메서드 6개와 코드를 공유하므로 필드를 직접 읽는다.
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

    /// <summary>모드가 만든 Volume을 카메라가 보도록 레이어를 고른다.</summary>
    internal static int VolumeLayer()
    {
        var main = Camera.main;
        var data = main == null ? null : main.GetComponent(Il2CppInterop.Runtime.Il2CppType.Of<HDAdditionalCameraData>())?.TryCast<HDAdditionalCameraData>();
        uint mask = data == null ? 1u : (uint)data.volumeLayerMask.value;
        return mask == 0 ? 0 : System.Numerics.BitOperations.TrailingZeroCount(mask);
    }
}
