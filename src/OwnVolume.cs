using System;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UObject = UnityEngine.Object;

namespace OperatorPerfFix;

/// <summary>A global volume created by the mod with one settings component.</summary>
internal sealed class OwnVolume<T> where T : VolumeComponent
{
    // Map priorities range from 100000 to 1000000000. These priorities place the mod's volume at either end of the sorted list.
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
