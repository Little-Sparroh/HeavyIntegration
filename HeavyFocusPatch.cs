using System.Reflection;
using HarmonyLib;
using UnityEngine.InputSystem;

namespace HeavyIntegration;

/// <summary>
/// Vanilla GearSlot.GetAdditionalBinding hard-blocks Focus on GearType.Heavy.
/// Drop weighting already supports any focused gear via PlayerData.RentRandomUpgrade
/// (50% chance to force focused gear's pool) and FilterUpgrades already includes heavies
/// at player level >= 5. We only need to re-enable the UI binding.
///
/// ToggleFocusedGear / SetupFocusedState / rainbow outline are unchanged and work once
/// focusedGearID is set.
/// </summary>
[HarmonyPatch(typeof(GearSlot))]
internal static class HeavyFocusPatch
{
    private static readonly FieldInfo WindowField = AccessTools.Field(typeof(GearSlot), "window");

    [HarmonyPatch(nameof(GearSlot.GetAdditionalBinding))]
    [HarmonyPostfix]
    private static void GetAdditionalBindingPostfix(
        GearSlot __instance,
        int index,
        ref InputAction __result,
        ref string label,
        ref bool bold)
    {
        if (ConfigManager.HeavyFocusEnabled == null || !ConfigManager.HeavyFocusEnabled.Value)
            return;

        // Only fill in when vanilla returned null (heavy block or other gate).
        if (__result != null)
            return;

        if (__instance?.Gear == null)
            return;

        IUpgradable gear = __instance.Gear;
        if (gear.GearType != GearType.Heavy)
            return;

        // Mirror vanilla gates from GearSlot.GetAdditionalBinding (minus the Heavy return).
        if (!LevelData.CanModifyGear)
            return;

        if (!PlayerData.GetGearData(gear).IsUnlocked)
            return;

        if (PlayerData.GetPlayerLevel() < PlayerData.MinFocusLevel)
            return;

        var window = WindowField?.GetValue(__instance) as GearSelectionWindow;
        if ((object)window == null || window.GetType() == typeof(ShowcaseGearSelectWindow))
            return;

        if (!gear.Info.HasWorldPoolUpgrades())
            return;

        label = TextBlocks.GetString("focus");
        bold = false;
        __result = PlayerInput.Controls.Menu.Favorite;
    }
}
