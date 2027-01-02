using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
#if !BEPINEX
using Il2Cpp;
#endif
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UObject = UnityEngine.Object;

namespace OperatorPerfFix;

/// <summary>
/// Mark stationary environment meshes missing the static shadow caster flag. Spread the work across frames.
/// Collect exclusions, classify renderers, watch for movement, then apply the flag.
/// </summary>
internal static class StaticShadowFix
{
    private enum Phase { Idle, Scripts, Classify, Probe, Apply, Restore }

    private readonly record struct Candidate(MeshRenderer Renderer, Transform Transform, Vector3 Position, Quaternion Rotation);

    // A matching class or base class name excludes the object and all its children.
    private static readonly string[] MovingScripts =
    {
        "NetworkBehaviour", "NetworkIdentity", "Door", "Vehicle", "Elevator", "Helicopter", "Rotor", "Drone",
        "Destruct", "Breakable", "Shootable", "GlassRound", "Interactable", "Weapon", "Attachment", "Ragdoll", "Player", "Bot",
        "Rotat", "Spin", "Swing", "Mover", "Moving", "Movement", "Float", "Buoy", "Boat", "Rhib", "Train", "Tween", "Cinemachine", "Rope", "Physics",
    };

    private static readonly Dictionary<IntPtr, string> Blocked = new();       // Native Transform pointer to exclusion reason.
    private static readonly Dictionary<IntPtr, string?> Verdicts = new();     // A null verdict means the object can be treated as static.
    private static readonly Dictionary<IntPtr, string?> ClassReasons = new(); // IL2CPP class to exclusion reason.
    private static readonly Dictionary<string, int> Skipped = new();
    private static readonly List<Candidate> Candidates = new();
    private static readonly List<MeshRenderer> Changed = new();
    private static readonly List<IntPtr> Chain = new();
    private static readonly Stopwatch Clock = new();

    private static Phase _phase;
    private static Il2CppReferenceArray<UObject>? _items;
    private static int _index, _moved, _dynamicSeen, _applied;
    private static float _probeUntil;
    private static string[] _extraKeywords = Array.Empty<string>();

    /// <summary>Short status code for the overlay and CSV.</summary>
    internal static string Status { get; private set; } = "wait";

    internal static void Begin()
    {
        Stop();
        // Drop destroyed renderers. Keep live renderers so the original flag can be restored.
        Changed.RemoveAll(r => r.m_CachedPtr == IntPtr.Zero);
        if (!Config.FixStaticShadowCasters.Value) { Status = "off"; return; }
        if (!SceneSelected()) { Status = "scene-skip"; return; }

        _extraKeywords = List(Config.StaticFixExtraExclusions.Value);
        Block<Rigidbody>();
        Block<Animator>();
        Block<Animation>();
        Block<CharacterController>();
        Block<PlayableDirector>();
        Block<Camera>();
        Start(Phase.Scripts, Find.Raw<MonoBehaviour>());
        Status = "scanning";
    }

    internal static void Restore()
    {
        Stop();
        if (Changed.Count == 0) { Status = "off"; return; }
        Start(Phase.Restore, null);
        Status = "restoring";
    }

    internal static void Update()
    {
        if (_phase == Phase.Idle) return;
        if (!Log.Try("[StaticShadow] Process shadow casters", Step)) { Stop(); Status = "error"; }
    }

    private static void Step()
    {
        if (_phase == Phase.Probe)
        {
            if (Time.unscaledTime < _probeUntil) return;
            Start(Phase.Apply, null);
        }

        int count = _phase switch { Phase.Apply => Candidates.Count, Phase.Restore => Changed.Count, _ => _items!.Length };
        // At 5 FPS, a fixed 2 ms budget can take minutes. Allow up to 10% of a slow frame.
        double budget = Math.Max(Math.Clamp(Config.StaticFixBudgetMs.Value, 0.25f, 50f), Math.Min(Time.unscaledDeltaTime * 100.0, 50.0));
        Clock.Restart();
        while (_index < count)
        {
            int i = _index++;
            switch (_phase)
            {
                case Phase.Scripts: InspectScript(i); break;
                case Phase.Classify: Classify(i); break;
                case Phase.Apply: Apply(Candidates[i]); break;
                case Phase.Restore: SetStatic(Changed[i], false); break;
            }
            if ((i & 15) == 0 && Clock.Elapsed.TotalMilliseconds > budget) return;
        }
        Next();
    }

    private static void Next()
    {
        switch (_phase)
        {
            case Phase.Scripts:
                Start(Phase.Classify, Find.Raw<MeshRenderer>());
                break;
            case Phase.Classify:
                _probeUntil = Time.unscaledTime + Math.Clamp(Config.StaticFixProbeSeconds.Value, 0f, 60f);
                Start(Phase.Probe, null);
                Status = $"probing({Candidates.Count})";
                break;
            case Phase.Apply:
                Report();
                RequestShadowRefresh();
                Status = $"fixed({_applied})";
                Stop();
                break;
            case Phase.Restore:
                Log.Info($"[StaticShadow] Restored {Changed.Count} casters.");
                Changed.Clear();
                RequestShadowRefresh();
                Status = "off";
                Stop();
                break;
        }
    }

    private static void Start(Phase phase, Il2CppReferenceArray<UObject>? items)
    {
        _phase = phase;
        _items = items;
        _index = 0;
    }

    private static void Stop()
    {
        Start(Phase.Idle, null);
        Blocked.Clear();
        Verdicts.Clear();
        Skipped.Clear();
        Candidates.Clear();
        ClassReasons.Clear();
        _moved = _dynamicSeen = _applied = 0;
    }

    private static void InspectScript(int index)
    {
        // Filter by class pointer before allocating wrappers for excluded scripts. A scene may have hundreds of thousands of scripts.
        IntPtr obj = Find.Pointer(_items!, index);
        if (obj == IntPtr.Zero) return;
        IntPtr klass = IL2CPP.il2cpp_object_get_class(obj);
        if (!ClassReasons.TryGetValue(klass, out var reason))
            ClassReasons[klass] = reason = MatchClass(klass);
        if (reason is null) return;
        var script = new MonoBehaviour(obj);
        if (script.m_CachedPtr != IntPtr.Zero) Blocked.TryAdd(script.transform.m_CachedPtr, reason);
    }

    private static string? MatchClass(IntPtr klass)
    {
        string? leaf = IL2CPP.il2cpp_class_get_name_(klass);
        for (; klass != IntPtr.Zero; klass = IL2CPP.il2cpp_class_get_parent(klass))
        {
            string name = IL2CPP.il2cpp_class_get_name_(klass) ?? "";
            if (name == nameof(MonoBehaviour)) return null;
            // Built-in names are case-sensitive so Rope does not match Property.
            if (MovingScripts.Any(k => name.Contains(k, StringComparison.Ordinal)) ||
                _extraKeywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase))) return leaf;
        }
        return null;
    }

    private static void Classify(int index)
    {
        IntPtr obj = Find.Pointer(_items!, index);
        if (obj == IntPtr.Zero) return;
        var renderer = new MeshRenderer(obj);
        if (renderer.m_CachedPtr == IntPtr.Zero || renderer.staticShadowCaster || renderer.shadowCastingMode == ShadowCastingMode.Off) return;
        _dynamicSeen++;
        var transform = renderer.transform;
        if (Verdict(transform) is { } reason)
        {
            Skipped[reason] = Skipped.GetValueOrDefault(reason) + 1;
            return;
        }
        Candidates.Add(new Candidate(renderer, transform, transform.position, transform.rotation));
    }

    /// <summary>Return the exclusion reason for this object or an ancestor. Share cached results between siblings.</summary>
    private static string? Verdict(Transform start)
    {
        Chain.Clear();
        string? reason = null;
        for (Transform? t = start; t is not null;)
        {
            IntPtr key = t.m_CachedPtr;
            if (Verdicts.TryGetValue(key, out reason)) break;
            Chain.Add(key);
            if (Blocked.TryGetValue(key, out reason)) break;
            var parent = t.parent;
            if (parent is null && t.gameObject.scene.name == "DontDestroyOnLoad") reason = "DontDestroyOnLoad";
            t = parent;
        }
        foreach (var key in Chain) Verdicts[key] = reason;
        return reason;
    }

    private static void Apply(Candidate c)
    {
        if (c.Renderer.m_CachedPtr == IntPtr.Zero || c.Transform.m_CachedPtr == IntPtr.Zero) return;
        // Unity's equality operator is approximate. Compare individual components to detect slow movement.
        Vector3 p = c.Transform.position, p0 = c.Position;
        Quaternion q = c.Transform.rotation, q0 = c.Rotation;
        if (p.x != p0.x || p.y != p0.y || p.z != p0.z || q.x != q0.x || q.y != q0.y || q.z != q0.z || q.w != q0.w) { _moved++; return; }
        SetStatic(c.Renderer, true);
        Changed.Add(c.Renderer);
        _applied++;
    }

    private static void SetStatic(MeshRenderer renderer, bool value)
    {
        if (renderer.m_CachedPtr != IntPtr.Zero) renderer.staticShadowCaster = value;
    }

    private static void Report()
    {
        Log.Info($"[StaticShadow] Scene '{SceneManager.GetActiveScene().name}': found {_dynamicSeen} dynamic casters, corrected {_applied}, " +
                 $"excluded {Skipped.Values.Sum()}, moved during observation {_moved}.");
        if (Skipped.Count > 0)
            Log.Info("[StaticShadow] Exclusion reasons: " + string.Join(", ", Skipped.OrderByDescending(p => p.Value).Take(12).Select(p => $"{p.Key} {p.Value}")));
    }

    /// <summary>Refresh cached shadow maps to reflect the updated caster flags.</summary>
    private static void RequestShadowRefresh()
    {
        foreach (var updater in Find.All<OnDemandShadowMapUpdate>())
            if (updater.hdLight != null) updater.hdLight.RequestShadowMapRendering();
    }

    private static void Block<T>() where T : Component
    {
        string reason = typeof(T).Name;
        foreach (var c in Find.All<T>()) Blocked.TryAdd(c.transform.m_CachedPtr, reason);
    }

    private static bool SceneSelected()
    {
        var filters = List(Config.StaticFixScenes.Value);
        if (filters.Length == 0) return true;
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            string name = SceneManager.GetSceneAt(i).name;
            if (filters.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase))) return true;
        }
        return false;
    }

    private static string[] List(string text) => text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
