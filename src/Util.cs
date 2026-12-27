using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace OperatorPerfFix;

internal static class Log
{
    private static readonly HashSet<string> Seen = new();
    internal static MelonLogger.Instance Out = null!;

    internal static void Info(string text) => Out.Msg(text);
    internal static void Warn(string text) => Out.Warning(text);

    /// <summary>같은 곳에서 매 프레임 실패해도 로그는 한 번만 남긴다.</summary>
    internal static void Once(string where, Exception e)
    {
        bool first;
        lock (Seen) first = Seen.Add(where);
        if (first) Out.Error($"{where} 실패 (이후 같은 오류는 생략): {e}");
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

    /// <summary>관리 래퍼를 만들지 않고 배열 원소의 IL2CPP 객체 포인터를 읽는다.</summary>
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
