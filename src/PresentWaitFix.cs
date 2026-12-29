using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace OperatorPerfFix;

/// <summary>
/// Unity's D3D11 backend waits indefinitely on DXGI frame events. A missed or failed Present can leave the wait unsignaled
/// after Alt-Tab. Apply a finite timeout in process memory.
/// </summary>
internal static unsafe class PresentWaitFix
{
    internal const int MinTimeoutMs = 100, MaxTimeoutMs = 10000;
    private const uint Infinite = 0xFFFFFFFF, PageExecuteReadWrite = 0x40;

    /// <summary>Before and After surround the mov r9d, imm32 instruction (41 B9 plus four bytes) at Rva.</summary>
    private sealed record Site(int Rva, string Before, string After);

    private static readonly Site[] Sites =
    {
        // Frame wait in GfxDeviceD3D11Base::WaitForLastPresentationAndGetTimestamp.
        new(0x1957530, "4438A160030000743E488B8150030000488945C0488B8158030000488945C80F1F00",
            "897C24204533C0488D55C0B902000000FF15240F66003DC000000074DDEB0C"),
        // Drain outstanding signals when reducing the frame queue length.
        new(0x18B10F2, "2BFE743F488B43084889442430488B43104889442438",
            "C7442420010000004533C0488D542430B902000000FF155D7370003DC000000074D883EF0175C1"),
    };

    private static byte* _module;
    private static uint _applied; // Zero until the patch has been applied.

    /// <summary>Short status code for the overlay and CSV.</summary>
    internal static string Status { get; private set; } = "off";

    internal static void Init()
    {
        if (!Config.FixAltTabPresentDeadlock.Value) return;
        int requested = Config.PresentWaitTimeoutMs.Value, timeout = Math.Clamp(requested, MinTimeoutMs, MaxTimeoutMs);
        if (timeout != requested) Log.Warn($"[PresentWait] PresentWaitTimeoutMs={requested} is outside the range {MinTimeoutMs} to {MaxTimeoutMs}. Using {timeout} ms.");

        Status = "skipped";
        string? error = Apply((byte*)GetModuleHandleW("UnityPlayer.dll"), (uint)timeout);
        if (error is not null)
        {
            Log.Warn($"[PresentWait] Skipped. {error}");
            return;
        }
        Status = $"{timeout}ms";
        Log.Info($"[PresentWait] Changed the wait from INFINITE to {timeout} ms at UnityPlayer.dll offsets 0x{Sites[0].Rva:X} and 0x{Sites[1].Rva:X}.");
    }

    internal static void Restore()
    {
        if (_applied == 0) return;
        string? error = Revert();
        if (error is not null)
        {
            Log.Warn($"[PresentWait] Could not restore the original timeout. {error}");
            return;
        }
        Status = "off";
        Log.Info("[PresentWait] Restored the original timeout (INFINITE).");
    }

    /// <summary>Write only if every site matches the original bytes. Return null on success or the reason for failure.</summary>
    internal static string? Apply(byte* module, uint timeoutMs)
    {
        if (module == null) return "Could not find UnityPlayer.dll";
        if (_applied != 0) return "Patch already applied";
        foreach (var site in Sites)
            if (!Matches(module, site, Infinite))
                return $"Code at 0x{site.Rva:X} differs from the verified build. The game may have been updated";

        for (int i = 0; i < Sites.Length; i++)
        {
            string? error = Write(module + Sites[i].Rva + 2, timeoutMs);
            if (error is null) continue;
            while (--i >= 0) error += Write(module + Sites[i].Rva + 2, Infinite) is { } undo ? $", rollback failed: {undo}" : "";
            return error;
        }
        _module = module;
        _applied = timeoutMs;
        return null;
    }

    /// <summary>Restore only sites that still contain the value written by this mod.</summary>
    internal static string? Revert()
    {
        string? error = null;
        foreach (var site in Sites)
            error ??= Matches(_module, site, _applied) ? Write(_module + site.Rva + 2, Infinite) : $"Another patch changed 0x{site.Rva:X}";
        if (error is null) _applied = 0;
        return error;
    }

    private static bool Matches(byte* module, Site site, uint timeout)
    {
        byte[] before = Convert.FromHexString(site.Before), after = Convert.FromHexString(site.After);
        byte* at = module + site.Rva;
        // Check the PE header's SizeOfImage first to avoid reading past the end of a smaller DLL.
        uint imageSize = *(uint*)(module + *(int*)(module + 0x3C) + 0x50);
        return site.Rva + 6L + after.Length <= imageSize
            && new ReadOnlySpan<byte>(at - before.Length, before.Length).SequenceEqual(before)
            && at[0] == 0x41 && at[1] == 0xB9 && *(uint*)(at + 2) == timeout
            && new ReadOnlySpan<byte>(at + 6, after.Length).SequenceEqual(after);
    }

    private static string? Write(byte* imm, uint value)
    {
        // Other threads may be executing here. Replace the aligned eight-byte cell containing the four-byte operand atomically.
        long* cell = (long*)((nint)imm & ~7);
        int shift = (int)(imm - (byte*)cell) * 8;
        if (shift > 32) return "The write would cross an eight-byte boundary";
        if (!VirtualProtect(cell, 8, PageExecuteReadWrite, out uint protection)) return LastError("VirtualProtect");
        long old = Volatile.Read(ref *cell);
        Interlocked.Exchange(ref *cell, (old & ~(0xFFFFFFFFL << shift)) | ((long)value << shift));
        if (!FlushInstructionCache(GetCurrentProcess(), cell, 8)) Log.Warn($"[PresentWait] {LastError("FlushInstructionCache")}");
        if (!VirtualProtect(cell, 8, protection, out _)) Log.Warn($"[PresentWait] Failed to restore memory protection: {LastError("VirtualProtect")}");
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
