#nullable enable
using System;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace OperatorPerfFix;

[BepInPlugin(Id, "OperatorPerfFix", "0.2.4")]
[BepInProcess("OPERATOR.exe")]
public sealed class Plugin : BasePlugin
{
    internal const string Id = "deathbycursed.OperatorPerfFix";
    internal static PerfFixMod? Runtime { get; private set; }
    private UnityAction<UnityEngine.SceneManagement.Scene, LoadSceneMode>? sceneCallback;
    private PerfDriver? driver;
    internal static Plugin? Current { get; private set; }

    public override void Load()
    {
        try
        {
            Runtime = new PerfFixMod();
            Runtime.Initialize(Config, Log);
            sceneCallback = new Action<UnityEngine.SceneManagement.Scene, LoadSceneMode>((scene, mode) => Runtime?.OnSceneWasLoaded(scene.name));
            SceneManager.add_sceneLoaded(sceneCallback);
            Current = this;
            driver = AddComponent<PerfDriver>();
            Log.LogInfo("OperatorPerfFix 0.2.4 initialized.");
        }
        catch
        {
            Stop(false);
            throw;
        }
    }

    public override bool Unload()
    {
        Stop(false);
        return true;
    }

    internal void Stop(bool quitting)
    {
        var runtime = Runtime;
        Runtime = null;
        Current = null;
        try
        {
            if (sceneCallback != null) SceneManager.remove_sceneLoaded(sceneCallback);
        }
        catch (Exception ex) { Log.LogWarning(ex); }
        finally
        {
            sceneCallback = null;
            try { runtime?.Shutdown(quitting); }
            catch (Exception ex) { Log.LogError(ex); }
            if (!quitting && driver != null) UnityEngine.Object.Destroy(driver);
            driver = null;
        }
    }
}

public sealed class PerfDriver : MonoBehaviour
{
    public PerfDriver(IntPtr ptr) : base(ptr) { }
    public void Update() => Plugin.Runtime?.OnUpdate();
    public void Start()
    {
        Plugin.Runtime?.Start();
        Plugin.Runtime?.OnSceneWasLoaded(SceneManager.GetActiveScene().name);
    }
    public void OnGUI() => Plugin.Runtime?.OnGUI();
    public void OnApplicationQuit() => Plugin.Current?.Stop(true);
}
