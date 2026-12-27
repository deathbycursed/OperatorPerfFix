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
/// 네이티브 코드를 공유하거나 게임 업데이트로 위치가 바뀐 메서드를 후킹하지 않도록 막는다(Il2CppInterop #284).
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
            Log.Info($"[패치] {key} 적용");
            return true;
        }
        catch (Exception e)
        {
            Log.Warn($"[패치] {key} 실패, 이 기능의 훅 없이 계속한다: {e}");
            return false;
        }
    }

    /// <summary>패치하기 전에 한 번만 계산한다. 결과는 재사용한다.</summary>
    internal static bool Check(string key, MethodBase? method)
    {
        if (Results.TryGetValue(key, out bool known)) return known;
        bool ok;
        try { ok = Verify(key, method); }
        catch (Exception e)
        {
            Log.Warn($"[RVA] {key}: 확인 중 오류가 나서 건너뛴다: {e.Message}");
            ok = false;
        }
        if (ok) Passed++; else Rejected++;
        return Results[key] = ok;
    }

    private static unsafe bool Verify(string key, MethodBase? method)
    {
        if (method is null) return Reject(key, "interop 어셈블리에 메서드가 없다");
        if (!Targets.TryGetValue(key, out var expected)) return Reject(key, "검증된 RVA 목록에 없다");
        if (expected.Sharing != 1) return Reject(key, $"메서드 {expected.Sharing}개가 RVA 0x{expected.Rva:X}를 함께 쓴다");
        if (GameAssembly == IntPtr.Zero) return Reject(key, "GameAssembly.dll 주소를 찾지 못했다");

        // 메서드 정보 포인터는 interop 타입의 정적 생성자가 채운다.
        RuntimeHelpers.RunClassConstructor(method.DeclaringType!.TypeHandle);
        var field = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(method);
        if (field?.GetValue(null) is not IntPtr info || info == IntPtr.Zero) return Reject(key, "네이티브 메서드 정보가 없다");

        var native = UnityVersionHandler.Wrap((Il2CppMethodInfo*)info);
        long rva = (long)native.MethodPointer - (long)GameAssembly;
        if (rva == expected.Rva)
        {
            string token = expected.Token == 0 || native.Token == expected.Token ? "" : $" (토큰은 다름: 0x{native.Token:X} / 0x{expected.Token:X})";
            Log.Info($"[RVA] {key}: 0x{rva:X} 일치{token}");
            return true;
        }

        string mismatch = $"실제 0x{rva:X}, 기대 0x{expected.Rva:X}";
        if (Config.StrictRvaCheck.Value) return Reject(key, mismatch + ". 게임이 업데이트됐을 수 있다");
        Log.Warn($"[RVA] {key}: {mismatch}. StrictRvaCheck=false라서 그대로 진행한다. 공유 여부는 확인할 수 없다");
        return true;
    }

    private static bool Reject(string key, string reason)
    {
        Log.Warn($"[RVA] {key}: 건너뜀. {reason}");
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
