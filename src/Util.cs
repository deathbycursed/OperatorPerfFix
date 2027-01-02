using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#if BEPINEX
using BepInEx.Logging;
#else
using MelonLoader;
#endif
using UnityEngine;
using UObject = UnityEngine.Object;

namespace OperatorPerfFix;

internal static class Log
{
    private static readonly HashSet<string> Seen = new();
#if BEPINEX
    internal static ManualLogSource Out = null!;

    internal static void Info(string text) => Out.LogInfo(text);
    internal static void Warn(string text) => Out.LogWarning(text);
#else
    internal static MelonLogger.Instance Out = null!;

    internal static void Info(string text) => Out.Msg(text);
    internal static void Warn(string text) => Out.Warning(text);
#endif

    /// <summary>Log only the first failure at each call site, even if it fails every frame.</summary>
    internal static void Once(string where, Exception e)
    {
        bool first;
        lock (Seen) first = Seen.Add(where);
#if BEPINEX
        if (first) Out.LogError($"{where} failed (subsequent errors suppressed): {e}");
#else
        if (first) Out.Error($"{where} failed (subsequent errors suppressed): {e}");
#endif
    }

    internal static bool Try(string where, Action action)
    {
        try { action(); return true; }
        catch (Exception e) { Once(where, e); return false; }
    }
}

internal static class Find
{
    internal static Il2CppReferenceArray<UObject> Raw<T>() where T : UObject =>
        UObject.FindObjectsByType(Il2CppType.Of<T>(), FindObjectsInactive.Include, FindObjectsSortMode.None);

    /// <summary>Read an array element's IL2CPP object pointer without allocating a managed wrapper.</summary>
    internal static unsafe IntPtr Pointer(Il2CppReferenceArray<UObject> array, int index) =>
        ((IntPtr*)(array.Pointer + 4 * IntPtr.Size))[index];

    internal static List<T> All<T>() where T : UObject
    {
        var raw = Raw<T>();
        var list = new List<T>(raw.Length);
        for (int i = 0; i < raw.Length; i++)
            if (raw[i]?.TryCast<T>() is { } item) list.Add(item);
        return list;
    }
}
