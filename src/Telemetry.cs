using System;
using System.Globalization;
using System.IO;
using System.Text;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OperatorPerfFix;

/// <summary>0.5초마다 한 번 집계해 화면과 CSV에 쓴다. 꺼져 있으면 아무 일도 하지 않는다.</summary>
internal static class Telemetry
{
    private const float Interval = 0.5f;
    private const string Header =
        "time,session_s,scene,fps_now,fps_avg,fps_1pct_low,frame_ms_max,cpu_ms,cpu_main_ms,cpu_render_ms,gpu_ms," +
        "shadow_req_per_frame,shadow_req_max,shadow_req_total,shadow_quality,shadow_quality_user,shadow_distance_hdrp_m,shadow_distance_qs_m," +
        "lod_bias,tex_current_mb,tex_desired_mb,vram_mb,dlssg_failures,hotfix";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly float[] Frames = new float[2048]; // 최근 프레임 시간(초)
    private static readonly float[] Sorted = new float[2048];
    private static readonly StringBuilder Text = new(1024);

    private static string _path = "";
    private static StreamWriter? _csv;
    private static Il2CppStructArray<FrameTiming>? _timing;
    private static bool _timingSupported;
    private static int _frameCount, _frameHead, _intervalFrames, _timingSamples;
    private static float _elapsed, _worst;
    private static double _cpu, _main, _render, _gpu;
    private static long _lastRequests, _firstRequests, _maxRequests;
    private static int _vram;

    private static GUIContent? _content;
    private static GUIStyle? _style;

    internal static bool Enabled { get; private set; }

    internal static void Init(string dataDir) => _path = Path.Combine(dataDir, "perf_telemetry.csv");

    internal static void Toggle()
    {
        if (Enabled) Stop(); else Start();
    }

    private static void Start()
    {
        _timing ??= new Il2CppStructArray<FrameTiming>(1);
        _timingSupported = FrameTimingManager.IsFeatureEnabled();
        if (!_timingSupported) Log.Warn("[텔레메트리] 이 빌드는 FrameTimingManager가 꺼져 있어 CPU/GPU 시간이 비어 있을 수 있다.");
        _vram = SystemInfo.graphicsMemorySize;
        _frameCount = _frameHead = 0;
        _lastRequests = OnDemandShadowMapUpdate.TotalShadowMapRequests;
        ResetInterval();
        _content ??= new GUIContent();
        _content.text = "OperatorPerfFix: measuring...";
        Log.Try("CSV 열기", OpenCsv);
        Enabled = true;
        Log.Info($"[텔레메트리] 켜짐. 기록 파일: {(_csv is null ? "없음(오버레이만)" : _path)}");
    }

    internal static void Stop()
    {
        if (!Enabled) return;
        Enabled = false;
        Log.Try("CSV 닫기", () => _csv?.Dispose());
        _csv = null;
        Log.Info("[텔레메트리] 꺼짐");
    }

    private static void OpenCsv()
    {
        // 열 구성이 다른 예전 파일에 이어 쓰면 표가 깨지므로 이름을 바꿔 보관한다.
        if (File.Exists(_path))
        {
            string? first;
            using (var reader = new StreamReader(_path)) first = reader.ReadLine();
            if (first != Header) File.Move(_path, Path.ChangeExtension(_path, $".{DateTime.Now:yyyyMMdd_HHmmss}.csv"));
        }
        bool isNew = !File.Exists(_path);
        _csv = new StreamWriter(new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
        if (isNew) _csv.WriteLine(Header);
    }

    internal static void Update()
    {
        if (!Enabled) return;
        float dt = Time.unscaledDeltaTime;
        Frames[_frameHead] = dt;
        _frameHead = (_frameHead + 1) % Frames.Length;
        _frameCount = Math.Min(_frameCount + 1, Frames.Length);
        _elapsed += dt;
        _worst = Math.Max(_worst, dt);
        _intervalFrames++;

        long requests = OnDemandShadowMapUpdate.TotalShadowMapRequests;
        _maxRequests = Math.Max(_maxRequests, requests - _lastRequests);
        _lastRequests = requests;

        FrameTimingManager.CaptureFrameTimings();
        if (FrameTimingManager.GetLatestTimings(1, _timing!) > 0)
        {
            var t = _timing![0];
            _cpu += t.cpuFrameTime;
            _main += t.cpuMainThreadFrameTime;
            _render += t.cpuRenderThreadFrameTime;
            _gpu += t.gpuFrameTime;
            _timingSamples++;
        }

        if (_elapsed < Interval) return;
        try { Publish(dt, requests); }
        finally { ResetInterval(); }
    }

    private static void ResetInterval()
    {
        _elapsed = _worst = 0f;
        _intervalFrames = _timingSamples = 0;
        _cpu = _main = _render = _gpu = 0;
        _maxRequests = 0;
        _firstRequests = _lastRequests;
    }

    private static void Publish(float dt, long requests)
    {
        string scene = SceneManager.GetActiveScene().name;
        double now = dt > 0 ? 1 / dt : 0, average = _intervalFrames / _elapsed, low = OnePercentLow();
        double n = _timingSamples > 0 ? _timingSamples : double.NaN;
        double cpu = _cpu / n, main = _main / n, render = _render / n, gpu = _gpu / n;
        double perFrame = (requests - _firstRequests) / (double)_intervalFrames;
        int quality = OnDemandShadowMapUpdate.VideoShadowQuality;
        float distance = float.NaN, legacyDistance = float.NaN;
        Log.Try("HDRP 그림자 거리 읽기", () => distance = ShadowDistance.ReadEffective());
        Log.Try("QualitySettings 그림자 거리 읽기", () => legacyDistance = QualitySettings.shadowDistance);
        float lod = QualitySettings.lodBias;
        double current = Texture.currentTextureMemory / 1048576.0, desired = Texture.desiredTextureMemory / 1048576.0;
        string hotfix = Hotfixes.Summary();

        Text.Clear();
        Text.Append(Inv, $"OperatorPerfFix  {scene}\n");
        Text.Append(Inv, $"FPS {now:0.0}  avg {average:0.0}  1% low {low:0.0}  worst {_worst * 1000:0.0} ms\n");
        Text.Append(Inv, $"CPU {cpu:0.0} ms (main {main:0.0}, render {render:0.0})  GPU {gpu:0.0} ms\n");
        Text.Append(Inv, $"Shadow maps/frame {perFrame:0.0} (max {_maxRequests})  quality {quality}  dist {distance:0} m\n");
        Text.Append(Inv, $"lodBias {lod:0.00}  Tex {current:0}/{desired:0} MB  VRAM {_vram} MB  DLSS-G fail {DlssgMonitor.Failures}\n");
        Text.Append(hotfix.Replace(" hdrp:", "\nhdrp:"));
        _content!.text = Text.ToString();

        if (_csv is null) return;
        Text.Clear();
        Text.Append(Inv, $"{DateTime.Now:yyyy-MM-ddTHH:mm:ss.fff},{Time.realtimeSinceStartup:0.00},");
        Quote(scene);
        Text.Append(Inv, $",{now:0.0},{average:0.0},{low:0.0},{_worst * 1000:0.00},");
        Number(cpu); Number(main); Number(render); Number(gpu);
        Text.Append(Inv, $"{perFrame:0.00},{_maxRequests},{requests},{quality},{QualityClamps.ShadowRequested},");
        Number(distance); Number(legacyDistance);
        Text.Append(Inv, $"{lod:0.000},{current:0},{desired:0},{_vram},{DlssgMonitor.Failures},");
        Quote(hotfix);
        if (Log.Try("CSV 쓰기", () => { _csv.WriteLine(Text); _csv.Flush(); })) return;
        _csv = null; // 디스크가 가득 찬 경우 등. 오버레이는 계속 쓴다.
    }

    /// <summary>최근 프레임(최대 2048개) 중 가장 느린 1%의 평균 FPS.</summary>
    private static double OnePercentLow()
    {
        Array.Copy(Frames, Sorted, _frameCount);
        Array.Sort(Sorted, 0, _frameCount);
        int slow = Math.Max(1, _frameCount / 100);
        double sum = 0;
        for (int i = _frameCount - slow; i < _frameCount; i++) sum += Sorted[i];
        return sum > 0 ? slow / sum : 0;
    }

    private static void Number(double value)
    {
        if (!double.IsNaN(value)) Text.Append(Inv, $"{value:0.00}");
        Text.Append(',');
    }

    private static void Quote(string value) => Text.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');

    internal static void Draw()
    {
        if (!Enabled || Event.current.type != EventType.Repaint) return;
        if (_style is null)
        {
            _style = new GUIStyle(GUI.skin.label) { fontSize = 14, wordWrap = false };
            _style.normal.textColor = Color.white;
        }
        var area = new Rect(10, 10, 760, 140);
        var previous = GUI.color;
        GUI.color = new Color(0, 0, 0, 0.65f);
        GUI.DrawTexture(area, Texture2D.whiteTexture);
        GUI.color = previous;
        GUI.Label(new Rect(area.x + 8, area.y + 4, area.width - 16, area.height - 8), _content, _style);
    }
}
