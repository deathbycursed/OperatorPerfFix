using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2CppInterop.Common;
using Il2CppInterop.Runtime.Runtime;

namespace OperatorPerfFix;

/// <summary>
/// Guard hooks against shared native code and targets moved by game updates (Il2CppInterop #284).
/// </summary>
internal static class RvaGuard
{
    private readonly record struct Target(uint Token, long Rva, int Sharing);

    private static readonly Dictionary<string, Target> Targets = Load();
    private static readonly Dictionary<string, bool> Results = new();
    private static readonly IntPtr GameAssembly = GetModuleHandleW("GameAssembly.dll");

    internal static int Passed { get; private set; }
    internal static int Rejected { get; private set; }

    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandleW(string name);

    internal static bool Patch(HarmonyLib.Harmony harmony, string key, MethodBase? target, MethodInfo? prefix = null, MethodInfo? postfix = null)
    {
        if (!Check(key, target)) return false;
        try
        {
            harmony.Patch(target, prefix is null ? null : new HarmonyMethod(prefix), postfix is null ? null : new HarmonyMethod(postfix));
            Log.Info($"[Patch] Applied {key}");
            return true;
        }
        catch (Exception e)
        {
            Log.Warn($"[Patch] Failed to apply {key}. Continuing without this hook: {e}");
            return false;
        }
    }

    /// <summary>Compute once before patching and reuse the result.</summary>
    internal static bool Check(string key, MethodBase? method)
    {
        if (Results.TryGetValue(key, out bool known)) return known;
        bool ok;
        try { ok = Verify(key, method); }
        catch (Exception e)
        {
            Log.Warn($"[RVA] Skipping {key} after a verification error: {e.Message}");
            ok = false;
        }
        if (ok) Passed++; else Rejected++;
        return Results[key] = ok;
    }

    private static unsafe bool Verify(string key, MethodBase? method)
    {
        if (method is null) return Reject(key, "Method missing from the interop assembly");
        if (!Targets.TryGetValue(key, out var expected)) return Reject(key, "Target missing from the verified RVA list");
        if (expected.Sharing != 1) return Reject(key, $"{expected.Sharing} methods share RVA 0x{expected.Rva:X}");
        if (GameAssembly == IntPtr.Zero) return Reject(key, "Could not resolve the GameAssembly.dll base address");

        // The interop type's static constructor initializes the method info pointer.
        RuntimeHelpers.RunClassConstructor(method.DeclaringType!.TypeHandle);
        var field = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(method);
        if (field?.GetValue(null) is not IntPtr info || info == IntPtr.Zero) return Reject(key, "Native method info unavailable");

        var native = UnityVersionHandler.Wrap((Il2CppMethodInfo*)info);
        long rva = (long)native.MethodPointer - (long)GameAssembly;
        if (rva == expected.Rva)
        {
            string token = expected.Token == 0 || native.Token == expected.Token ? "" : $" (token mismatch: actual 0x{native.Token:X}, expected 0x{expected.Token:X})";
            Log.Info($"[RVA] {key}: matched 0x{rva:X}{token}");
            return true;
        }

        string mismatch = $"actual 0x{rva:X}, expected 0x{expected.Rva:X}";
        if (Config.StrictRvaCheck.Value) return Reject(key, mismatch + ". The game may have been updated");
        Log.Warn($"[RVA] {key}: {mismatch}. Continuing because StrictRvaCheck=false. Code sharing could not be verified.");
        return true;
    }

    private static bool Reject(string key, string reason)
    {
        Log.Warn($"[RVA] Skipping {key}. {reason}");
        return false;
    }

    private static Dictionary<string, Target> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("rva_targets.tsv")!;
        using var reader = new StreamReader(stream);
        var map = new Dictionary<string, Target>();
        while (reader.ReadLine() is { } line)
        {
            if (!line.StartsWith("0x", StringComparison.Ordinal)) continue;
            var p = line.Split('\t');
            map.Add(p[3], new Target((uint)Hex(p[0]), Hex(p[1]), int.Parse(p[2], CultureInfo.InvariantCulture)));
        }
        return map;
    }

    private static long Hex(string text) => long.Parse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
