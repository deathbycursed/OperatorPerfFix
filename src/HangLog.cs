using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace OperatorPerfFix;

/// <summary>
/// The main thread calls Beat once per frame. A background thread records stalls and writes small stack minidumps.
/// The background thread handles log writes without accessing Unity or IL2CPP objects.
/// </summary>
internal sealed class HangLog : IDisposable
{
    private const long MaxLogBytes = 1 << 20;
    private const int MaxHitchLines = 300;

    private readonly string _folder;
    private readonly int _hitchMs, _stallMs, _maxDumps;
    private readonly ManualResetEventSlim _stop = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _lines = new();
    private readonly Thread _thread;
    private long _lastBeat;      // Stopwatch timestamp, or zero before the first frame.
    private int _gc0, _gc2, _hitches, _dumps;
    private volatile string _scene = "Startup";

    /// <param name="hitchMs">Log frames that take at least this many milliseconds. Zero disables hitch logging.</param>
    /// <param name="stallMs">Milliseconds without a completed frame before reporting a stall.</param>
    internal HangLog(string folder, int hitchMs, int stallMs, int maxDumps)
    {
        (_folder, _hitchMs, _stallMs, _maxDumps) = (folder, hitchMs, stallMs, maxDumps);
        Directory.CreateDirectory(folder);
        string log = LogPath;
        if (File.Exists(log) && new FileInfo(log).Length > MaxLogBytes) File.Move(log, Path.Combine(folder, "hang.old.log"), true);
        _lines.Enqueue(Stamp("[HangLog] Session started"));
        _thread = new Thread(Watch) { IsBackground = true, Name = "PerfFix hang log" };
        _thread.Start();
    }

    internal string LogPath => Path.Combine(_folder, "hang.log");

    internal void Scene(string name) => _scene = name;

    /// <summary>Called once per frame on the main thread. Normal frames allocate no memory.</summary>
    internal void Beat()
    {
        long now = Stopwatch.GetTimestamp(), last = Interlocked.Exchange(ref _lastBeat, now);
        int gc0 = GC.CollectionCount(0), gc2 = GC.CollectionCount(2);
        double ms = (now - last) * 1000.0 / Stopwatch.Frequency;
        if (last != 0 && _hitchMs > 0 && ms >= _hitchMs && _hitches < MaxHitchLines)
        {
            _hitches++;
            _lines.Enqueue(Stamp($"[HangLog] Hitch {ms:0} ms, scene {_scene}, managed GC collections: gen 0 +{gc0 - _gc0}, gen 2 +{gc2 - _gc2}"));
            if (_hitches == MaxHitchLines) _lines.Enqueue(Stamp("[HangLog] Hitch log limit reached for this session."));
        }
        (_gc0, _gc2) = (gc0, gc2);
    }

    private void Watch()
    {
        long reported = 0;
        while (!_stop.Wait(Math.Clamp(_stallMs / 8, 50, 1000)))
        {
            Flush();
            long beat = Interlocked.Read(ref _lastBeat);
            if (beat == 0 || beat == reported) continue;
            double ms = (Stopwatch.GetTimestamp() - beat) * 1000.0 / Stopwatch.Frequency;
            if (ms < _stallMs) continue;
            reported = beat;      // Report each stall once.
            try { Record(ms); }
            catch (Exception e) { _lines.Enqueue(Stamp($"[HangLog] Failed to record stall: {e.Message}")); }
        }
        Flush();
    }

    private void Record(double ms)
    {
        using var process = Process.GetCurrentProcess();
        // Flush the stall entry first because writing a dump can also hang.
        _lines.Enqueue(Stamp($"[HangLog] Stall {ms:0} ms, scene {_scene}, private memory {process.PrivateMemorySize64 >> 20} MiB, working set {process.WorkingSet64 >> 20} MiB"));
        Flush();
        if (_dumps >= _maxDumps) return;
        _dumps++;
        string path = Path.Combine(_folder, $"hang-{DateTime.Now:yyyyMMdd-HHmmss}.dmp");
        using var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        const int threadInfo = 0x1000, unloadedModules = 0x20;
        bool ok = MiniDumpWriteDump(process.Handle, process.Id, file.SafeFileHandle, threadInfo | unloadedModules, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        int error = Marshal.GetLastWin32Error();
        _lines.Enqueue(Stamp(ok ? $"[HangLog] Wrote dump {Path.GetFileName(path)}" : $"[HangLog] Dump failed with error 0x{error:X}"));
    }

    private void Flush()
    {
        if (_lines.IsEmpty) return;
        var text = new System.Text.StringBuilder();
        while (_lines.TryDequeue(out string? line)) text.AppendLine(line);
        try { File.AppendAllText(LogPath, text.ToString()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }      // Let the game continue if the log cannot be written.
    }

    private static string Stamp(string text) => $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {text}";

    public void Dispose()
    {
        _stop.Set();
        _thread.Join(2000);
    }

    [DllImport("dbghelp.dll", SetLastError = true)]
    private static extern bool MiniDumpWriteDump(IntPtr process, int id, Microsoft.Win32.SafeHandles.SafeFileHandle file, int type,
                                                 IntPtr exception, IntPtr userStream, IntPtr callback);
}
