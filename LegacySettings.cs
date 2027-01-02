using System;
using System.IO;
using System.Text.Json;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace OperatorPerfFix;

internal static class LegacySettings
{
    // Import known, scalar MelonPreferences keys once. Never write to the old loader's files.
    internal static void Import(ConfigFile config, ManualLogSource log)
    {
        if (File.Exists(config.ConfigFilePath)) return;
        var path = Path.Combine(Paths.GameRootPath, "UserData", "MelonPreferences.cfg");
        if (!File.Exists(path)) return;
        const string section = "OperatorPerfFix";
        bool active = false;
        int count = 0;
        try
        {
            foreach (var line in File.ReadLines(path))
            {
                var text = line.Trim();
                if (text.StartsWith("[")) { active = text == "[" + section + "]"; continue; }
                int split = text.IndexOf('=');
                if (!active || split <= 0 || text.StartsWith("#")) continue;
                var key = text[..split].Trim();
                if (key is "HangLog" or "EnableDeveloperKeys" or "StrictRvaCheck") continue;
                var def = new ConfigDefinition(section, key);
                if (!config.ContainsKey(def)) continue;
                var value = text[(split + 1)..].Trim();
                if (value.StartsWith('"'))
                {
                    try { value = JsonSerializer.Deserialize<string>(value) ?? ""; }
                    catch (JsonException) { log.LogWarning($"Skipped malformed legacy setting {key}."); continue; }
                }
                config[def].SetSerializedValue(value);
                count++;
            }
            log.LogInfo($"Read {count} settings from the old {section} section.");
        }
        catch (Exception e) { log.LogWarning($"Legacy settings import stopped at {count} entries. {e.Message}"); }
    }
}
