using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#if BEPINEX
using TND.FrameGen;
#else
using Il2CppTND.FrameGen;
#endif
using UnityEngine;

namespace OperatorPerfFix;

/// <summary>
/// DLSSFrameGenPluginD3D.dll logs failures directly. Count them in Player.log because there is no managed call site to hook.
/// </summary>
internal static class DlssgMonitor
{
    private static readonly byte[] Pattern = Encoding.ASCII.GetBytes("[DLSS-G] Setting options failed!");
    private static string _path = "";
    private static long _offset, _failures, _handledAt;
    private static int _busy;
    private static float _next;

    internal static long Failures => Interlocked.Read(ref _failures);

    internal static void Init()
    {
        _path = Application.consoleLogPath ?? "";
        if (File.Exists(_path)) _offset = new FileInfo(_path).Length;
        else Log.Warn("[DLSS-G] Could not find Player.log to count setup failures.");
    }

    internal static void Update()
    {
        bool suppress = Hotfixes.Active && Config.SuppressDlssgSpam.Value;
        if (_path.Length == 0 || !(suppress || Telemetry.Enabled) || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 2f;
        if (Interlocked.Exchange(ref _busy, 1) == 0) Task.Run(Scan);

        if (!suppress || Failures - _handledAt < Math.Max(1, Config.DlssgFailureThreshold.Value)) return;
        _handledAt = Failures;
        if (!FrameGenManager.IsFrameGenEnabled) return;
        // The game uses this function when switching providers fails. It preserves the saved setting.
        FrameGenManager.SetFrameGenEnabled(false);
        Log.Warn($"[DLSS-G] Disabled frame generation after {Failures} setup failures. You can enable it again in the game menu.");
    }

    private static void Scan()
    {
        try
        {
            using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length < _offset) _offset = 0;
            file.Position = _offset;
            var buffer = new byte[1 << 16];
            int kept = 0;
            for (int read; (read = file.Read(buffer, kept, buffer.Length - kept)) > 0;)
            {
                _offset += read;
                int length = kept + read, from = 0;
                for (int hit; (hit = buffer.AsSpan(from, length - from).IndexOf(Pattern)) >= 0; from += hit + Pattern.Length)
                    Interlocked.Increment(ref _failures);
                // Keep the tail so the next read can match messages split across reads.
                kept = Math.Min(length - from, Pattern.Length - 1);
                Buffer.BlockCopy(buffer, length - kept, buffer, 0, kept);
            }
            _offset -= kept;
        }
        catch (IOException) { /* Retry on the next update if the game is writing to the log. */ }
        catch (Exception e) { Log.Once("[DLSS-G] Read Player.log", e); }
        finally { Volatile.Write(ref _busy, 0); }
    }
}
