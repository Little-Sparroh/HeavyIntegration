using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace HeavyIntegration;

public static class ConfigManager
{
    private const float DebounceSeconds = 0.25f;

    private static ConfigFile config;
    private static ManualLogSource logger;
    private static FileSystemWatcher configWatcher;
    private static volatile bool reloadPending;
    private static float lastReloadTime;

    // Loadout
    public static ConfigEntry<bool> LoadoutEnabled { get; private set; }
    public static ConfigEntry<int> HeavyGearId { get; private set; }
    public static ConfigEntry<bool> ReapplyAfterDrop { get; private set; }

    // Ammo regen
    public static ConfigEntry<bool> AmmoRegenEnabled { get; private set; }
    public static ConfigEntry<float> RegenMultiplier { get; private set; }
    public static ConfigEntry<bool> PlayAmmoSound { get; private set; }

    // Focus
    public static ConfigEntry<bool> HeavyFocusEnabled { get; private set; }

    // Selection UI
    public static ConfigEntry<bool> SelectionUiEnabled { get; private set; }


    public static void Initialize(ConfigFile configFile, ManualLogSource log)
    {
        config = configFile;
        logger = log;

        LoadoutEnabled = config.Bind(
            "Loadout",
            "Enabled",
            true,
            "When enabled, the selected heavy weapon is kept in your stored (heavy) loadout slot.");

        HeavyGearId = config.Bind(
            "Loadout",
            "Heavy Gear Id",
            0,
            "GearInfo.ID of the loadout heavy weapon. 0 = none (empty). Prefer selecting in the gear menu.");

        ReapplyAfterDrop = config.Bind(
            "Loadout",
            "Reapply After Drop",
            true,
            "When true, dropping or clearing a temporary stored pickup restores your loadout heavy.");

        AmmoRegenEnabled = config.Bind(
            "Ammo Regen",
            "Enable Feature",
            true,
            "When enabled, heavy weapons gain magazine ammo from damage dealt by your other main weapon.");

        RegenMultiplier = config.Bind(
            "Ammo Regen",
            "Regen Multiplier",
            1.0f,
            "Multiplier on vanilla damage-to-ammo conversion density for the heavy magazine. 1.0 = same density primaries use; raise if regen feels weak.");

        PlayAmmoSound = config.Bind(
            "Ammo Regen",
            "Play Ammo Sound",
            false,
            "Play the ammo refund sound when heavy magazine ammo is restored from damage.");

        HeavyFocusEnabled = config.Bind(
            "Focus",
            "Enable Heavy Focus",
            true,
            "When enabled, unlocked heavies can be Focused in the gear menu (Favorite bind), skewing upgrade drops toward that heavy like primaries.");

        SelectionUiEnabled = config.Bind(
            "Selection UI",
            "Enable Feature",
            true,
            "When enabled, the heavy crate picker lays out extra slots and scrolls when many heavies are unlocked.");

        try
        {
            SetupFileWatcher();
        }
        catch (Exception ex)
        {
            logger.LogError($"Error setting up config file watcher: {ex.Message}");
        }

    }

    public static void SetHeavyGearId(int id)
    {
        if (HeavyGearId == null)
            return;

        if (HeavyGearId.Value == id)
            return;

        HeavyGearId.Value = id;
        config.Save();
    }

    public static void Tick()
    {
        if (!reloadPending)
            return;

        if (Time.unscaledTime - lastReloadTime < DebounceSeconds)
            return;

        reloadPending = false;
        lastReloadTime = Time.unscaledTime;

        try
        {
            config.Reload();
            logger.LogInfo("Config reloaded from disk.");
            HeavyLoadoutService.OnConfigReloaded();
        }
        catch (Exception ex)
        {
            logger.LogError($"Error reloading config: {ex.Message}");
        }
    }

    public static void Dispose()
    {
        if (configWatcher == null)
            return;

        configWatcher.EnableRaisingEvents = false;
        configWatcher.Changed -= OnConfigFileChanged;
        configWatcher.Created -= OnConfigFileChanged;
        configWatcher.Renamed -= OnConfigFileChanged;
        configWatcher.Dispose();
        configWatcher = null;
    }

    private static void SetupFileWatcher()
    {
        configWatcher = new FileSystemWatcher(Paths.ConfigPath, $"{HeavyIntegrationPlugin.PluginGUID}.cfg");
        configWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName;
        configWatcher.Changed += OnConfigFileChanged;
        configWatcher.Created += OnConfigFileChanged;
        configWatcher.Renamed += OnConfigFileChanged;
        configWatcher.EnableRaisingEvents = true;
    }

    private static void OnConfigFileChanged(object sender, FileSystemEventArgs e)
    {
        reloadPending = true;
    }
}
