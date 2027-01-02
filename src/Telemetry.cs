using System;
using System.Globalization;
using System.IO;
using System.Text;
#if !BEPINEX
using Il2Cpp;
#endif
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OperatorPerfFix;

/// <summary>When enabled, aggregate samples every half second and report them in the overlay and CSV.</summary>
internal static class Telemetry
{
    private const float Interval = 0.5f;
    private const string Header =
        "time,session_s,scene,fps_now,fps_avg,fps_1pct_low,frame_ms_max,cpu_ms,cpu_main_ms,cpu_render_ms,gpu_ms," +
        "shadow_req_per_frame,shadow_req_max,shadow_req_total,shadow_quality,shadow_quality_user,shadow_distance_hdrp_m,shadow_distance_qs_m," +
        "lod_bias,tex_current_mb,tex_desired_mb,vram_mb,dlssg_failures,hotfix";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly float[] Frames = new float[2048]; // Recent frame times in seconds.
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
        if (!_timingSupported) Log.Warn("[Telemetry] FrameTimingManager is disabled in this build. CPU and GPU times may be unavailable.");
        _vram = SystemInfo.graphicsMemorySize;
        _frameCount = _frameHead = 0;
        _lastRequests = OnDemandShadowMapUpdate.TotalShadowMapRequests;
        ResetInterval();
        _content ??= new GUIContent();
        _content.text = "OperatorPerfFix: measuring...";
        Log.Try("[Telemetry] Open CSV", OpenCsv);
        Enabled = true;
        Log.Info($"[Telemetry] Enabled. CSV: {(_csv is null ? "unavailable (overlay only)" : _path)}");
    }

    internal static void Stop()
    {
        if (!Enabled) return;
        Enabled = false;
        Log.Try("[Telemetry] Close CSV", () => _csv?.Dispose());
        _csv = null;
        Log.Info("[Telemetry] Disabled.");
    }

    private static void OpenCsv()
    {
        // Archive older CSV files with a different column layout before writing new samples.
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
        Log.Try("[Telemetry] Read HDRP shadow distance", () => distance = ShadowDistance.ReadEffective());
        Log.Try("[Telemetry] Read QualitySettings shadow distance", () => legacyDistance = QualitySettings.shadowDistance);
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
        if (Log.Try("[Telemetry] Write CSV", () => { _csv.WriteLine(Text); _csv.Flush(); })) return;
        _csv = null; // Keep the overlay active if writing fails, for example when the disk is full.
    }

    /// <summary>Average FPS for the slowest 1% of recent frames (up to 2048 frames).</summary>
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
