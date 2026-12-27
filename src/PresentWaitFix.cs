using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace OperatorPerfFix;

/// <summary>
/// UnityPlayer의 D3D11 코드는 DXGI 프레임 대기 객체를 INFINITE로 기다린다. Present가 빠지거나 실패해 신호를 잃으면
/// Alt-Tab 뒤 영원히 멈추므로, 메모리에서 대기 상한만 유한한 값으로 바꾼다. 디스크의 파일은 건드리지 않는다.
/// </summary>
internal static unsafe class PresentWaitFix
{
    internal const int MinTimeoutMs = 100, MaxTimeoutMs = 10000;
    private const uint Infinite = 0xFFFFFFFF, PageExecuteReadWrite = 0x40;

    /// <summary>Before 바로 뒤, Rva 위치에 mov r9d, imm32(41 B9 + 4바이트)가 있고 그 뒤에 After가 이어진다.</summary>
    private sealed record Site(int Rva, string Before, string After);

    private static readonly Site[] Sites =
    {
        // GfxDeviceD3D11Base::WaitForLastPresentationAndGetTimestamp의 프레임 대기
        new(0x1957530, "4438A160030000743E488B8150030000488945C0488B8158030000488945C80F1F00",
            "897C24204533C0488D55C0B902000000FF15240F66003DC000000074DDEB0C"),
        // 프레임 큐 길이를 줄일 때 남는 신호를 거두는 대기
        new(0x18B10F2, "2BFE743F488B43084889442430488B43104889442438",
            "C7442420010000004533C0488D542430B902000000FF155D7370003DC000000074D883EF0175C1"),
    };

    private static byte* _module;
    private static uint _applied; // 0이면 적용하지 않은 상태

    /// <summary>오버레이와 CSV에 쓰는 짧은 상태 코드.</summary>
    internal static string Status { get; private set; } = "off";

    internal static void Init()
    {
        if (!Config.FixAltTabPresentDeadlock.Value) return;
        int requested = Config.PresentWaitTimeoutMs.Value, timeout = Math.Clamp(requested, MinTimeoutMs, MaxTimeoutMs);
        if (timeout != requested) Log.Warn($"[PresentWait] PresentWaitTimeoutMs={requested}은 범위({MinTimeoutMs}~{MaxTimeoutMs}) 밖이라 {timeout}을 쓴다.");

        Status = "skipped";
        string? error = Apply((byte*)GetModuleHandleW("UnityPlayer.dll"), (uint)timeout);
        if (error is not null)
        {
            Log.Warn($"[PresentWait] 건너뜀. {error}");
            return;
        }
        Status = $"{timeout}ms";
        Log.Info($"[PresentWait] UnityPlayer.dll+0x{Sites[0].Rva:X}, 0x{Sites[1].Rva:X} 대기 상한 INFINITE -> {timeout} ms 적용");
    }

    internal static void Restore()
    {
        if (_applied == 0) return;
        string? error = Revert();
        if (error is not null)
        {
            Log.Warn($"[PresentWait] 원본 복원 실패. {error}");
            return;
        }
        Status = "off";
        Log.Info("[PresentWait] 대기 상한을 원본(INFINITE)으로 복원");
    }

    /// <summary>모든 위치가 원본과 정확히 같을 때만 쓴다. 성공하면 null, 아니면 이유를 돌려준다.</summary>
    internal static string? Apply(byte* module, uint timeoutMs)
    {
        if (module == null) return "UnityPlayer.dll을 찾지 못했다";
        if (_applied != 0) return "이미 적용돼 있다";
        foreach (var site in Sites)
            if (!Matches(module, site, Infinite))
                return $"0x{site.Rva:X}의 코드가 검증된 빌드와 다르다. 게임이 업데이트됐을 수 있다";

        for (int i = 0; i < Sites.Length; i++)
        {
            string? error = Write(module + Sites[i].Rva + 2, timeoutMs);
            if (error is null) continue;
            while (--i >= 0) error += Write(module + Sites[i].Rva + 2, Infinite) is { } undo ? $", 되돌리기 실패: {undo}" : "";
            return error;
        }
        _module = module;
        _applied = timeoutMs;
        return null;
    }

    /// <summary>우리가 쓴 값이 그대로 있는 위치만 되돌린다.</summary>
    internal static string? Revert()
    {
        string? error = null;
        foreach (var site in Sites)
            error ??= Matches(_module, site, _applied) ? Write(_module + site.Rva + 2, Infinite) : $"0x{site.Rva:X}를 다른 코드가 바꿨다";
        if (error is null) _applied = 0;
        return error;
    }

    private static bool Matches(byte* module, Site site, uint timeout)
    {
        byte[] before = Convert.FromHexString(site.Before), after = Convert.FromHexString(site.After);
        byte* at = module + site.Rva;
        // 더 작은 DLL에서 범위 밖을 읽으면 게임이 꺼지므로 PE 헤더의 SizeOfImage를 먼저 본다.
        uint imageSize = *(uint*)(module + *(int*)(module + 0x3C) + 0x50);
        return site.Rva + 6L + after.Length <= imageSize
            && new ReadOnlySpan<byte>(at - before.Length, before.Length).SequenceEqual(before)
            && at[0] == 0x41 && at[1] == 0xB9 && *(uint*)(at + 2) == timeout
            && new ReadOnlySpan<byte>(at + 6, after.Length).SequenceEqual(after);
    }

    private static string? Write(byte* imm, uint value)
    {
        // 다른 스레드가 실행 중일 수 있으므로 4바이트를 포함하는 정렬된 8바이트를 한 번에 바꾼다.
        long* cell = (long*)((nint)imm & ~7);
        int shift = (int)(imm - (byte*)cell) * 8;
        if (shift > 32) return "쓸 위치가 8바이트 경계를 넘는다";
        if (!VirtualProtect(cell, 8, PageExecuteReadWrite, out uint protection)) return LastError("VirtualProtect");
        long old = Volatile.Read(ref *cell);
        Interlocked.Exchange(ref *cell, (old & ~(0xFFFFFFFFL << shift)) | ((long)value << shift));
        if (!FlushInstructionCache(GetCurrentProcess(), cell, 8)) Log.Warn($"[PresentWait] {LastError("FlushInstructionCache")}");
        if (!VirtualProtect(cell, 8, protection, out _)) Log.Warn($"[PresentWait] 메모리 보호 속성 복원 실패: {LastError("VirtualProtect")}");
        return null;
    }

    private static string LastError(string api) => $"{api}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}";

    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandleW(string name);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool VirtualProtect(void* address, nuint size, uint protection, out uint old);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool FlushInstructionCache(IntPtr process, void* address, nuint size);

    [DllImport("kernel32")]
    private static extern IntPtr GetCurrentProcess();
}
