using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Il2CppTND.FrameGen;
using UnityEngine;

namespace OperatorPerfFix;

/// <summary>
/// 실패 메시지는 네이티브 DLSSFrameGenPluginD3D.dll이 직접 남긴다. 관리 코드에 후킹할 호출 지점이 없어서 Player.log에서 센다.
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
        else Log.Warn("[DLSS-G] Player.log를 찾지 못해 실패 횟수를 셀 수 없다.");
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
        // 게임도 공급자 전환에 실패하면 같은 함수로 프레임 생성을 끈다. 저장된 설정은 바뀌지 않는다.
        FrameGenManager.SetFrameGenEnabled(false);
        Log.Warn($"[DLSS-G] 설정 실패가 {Failures}번 쌓여 프레임 생성을 껐다. 게임 메뉴에서 다시 켤 수 있다.");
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
                // 두 번에 걸쳐 읽힌 메시지를 놓치지 않도록 끝부분을 남긴다.
                kept = Math.Min(length - from, Pattern.Length - 1);
                Buffer.BlockCopy(buffer, length - kept, buffer, 0, kept);
            }
            _offset -= kept;
        }
        catch (IOException) { /* 게임이 로그를 쓰는 중이면 다음 주기에 이어서 읽는다. */ }
        catch (Exception e) { Log.Once("DLSS-G 로그 읽기", e); }
        finally { Volatile.Write(ref _busy, 0); }
    }
}
