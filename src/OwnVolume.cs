using System;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UObject = UnityEngine.Object;

namespace OperatorPerfFix;

/// <summary>모드가 만드는 전역 Volume 하나와 그 안의 설정 하나.</summary>
internal sealed class OwnVolume<T> where T : VolumeComponent
{
    // 게임 맵은 100000부터 1000000000까지 쓴다. 정렬은 단순 비교라서 이 값이면 항상 맨 끝이나 맨 앞에 온다.
    internal const float Highest = 1e30f, Lowest = -1e30f;

    private readonly string _name;
    private readonly Action<T> _setup;
    private Volume? _volume;
    private T? _settings;

    internal OwnVolume(string name, Action<T> setup)
    {
        _name = name;
        _setup = setup;
    }

    internal bool Enabled => _volume != null && _volume.enabled;

    internal T Enable(float priority)
    {
        if (_volume == null || _settings == null) Create();
        _volume!.gameObject.layer = MainCamera.VolumeLayer();
        _volume.priority = priority;
        _volume.enabled = true;
        return _settings!;
    }

    internal void Disable()
    {
        if (_volume != null) _volume.enabled = false;
    }

    private void Create()
    {
        var profile = ScriptableObject.CreateInstance(Il2CppType.Of<VolumeProfile>()).Cast<VolumeProfile>();
        profile.hideFlags = HideFlags.HideAndDontSave;
        _settings = profile.Add(Il2CppType.Of<T>(), false).Cast<T>();
        _settings.hideFlags = HideFlags.HideAndDontSave;
        _setup(_settings);

        var holder = new GameObject("OperatorPerfFix." + _name) { hideFlags = HideFlags.HideAndDontSave };
        UObject.DontDestroyOnLoad(holder);
        _volume = holder.AddComponent(Il2CppType.Of<Volume>()).Cast<Volume>();
        _volume.enabled = false;
        _volume.isGlobal = true;
        _volume.weight = 1f;
        _volume.sharedProfile = profile;
    }
}
