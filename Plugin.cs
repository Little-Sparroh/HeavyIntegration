using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace HeavyIntegration;

[BepInPlugin(PluginGUID, PluginName, PluginVersion)]
[MycoMod(null, ModFlags.IsSandbox)]
public class HeavyIntegrationPlugin : BaseUnityPlugin
{
    public const string PluginGUID = "sparroh.heavyintegration";
    public const string PluginName = "HeavyIntegration";
    public const string PluginVersion = "1.0.0";


    internal static ManualLogSource Log;
    private Harmony _harmony;

    private void Awake()
    {
        Log = Logger;

        try
        {
            ConfigManager.Initialize(Config, Log);

            _harmony = new Harmony(PluginGUID);

            // Loadout heavy
            _harmony.PatchAll(typeof(GearSlotClickPatch));
            _harmony.PatchAll(typeof(GearSelectionWindowPatch));
            _harmony.PatchAll(typeof(PlayerGearPatches));

            // Focus on heavies
            _harmony.PatchAll(typeof(HeavyFocusPatch));

            // Ammo regen (targeted AccessTools patch)
            HeavyAmmoRegenPatch.Apply(_harmony, Log);

            // Selection UI (scrollable heavy crate list + ScrollArea guard)
            _harmony.PatchAll(typeof(ScrollAreaNullGuard));
            _harmony.PatchAll(typeof(WeaponSelectWindowSetupPatch));

            Log.LogInfo(
                $"{PluginName} v{PluginVersion} loaded — loadout heavy, ammo regen, heavy focus, selection UI.");

        }
        catch (Exception ex)
        {
            Log.LogError($"Failed to initialize {PluginName}: {ex}");
        }
    }

    private void Update()
    {
        ConfigManager.Tick();
    }

    private void OnDestroy()
    {
        try
        {
            ConfigManager.Dispose();
            _harmony?.UnpatchSelf();
        }
        catch (Exception ex)
        {
            Log?.LogError($"Failed to tear down {PluginName}: {ex}");
        }
    }
}
