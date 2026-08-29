using System.Reflection;
using HarmonyLib;
using Pigeon.Movement;
using Pigeon.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace HeavyIntegration;

/// <summary>
/// Heavy list left-click → set/clear loadout heavy.
/// Right-click still inspects via vanilla OnClick path.
/// Focus uses Menu.Favorite (separate binding) — see HeavyFocusPatch.
/// </summary>

[HarmonyPatch(typeof(GearSlot))]
internal static class GearSlotClickPatch
{
    private static readonly FieldInfo SlotField = AccessTools.Field(typeof(GearSlot), "slot");
    private static readonly FieldInfo ButtonField = AccessTools.Field(typeof(GearSlot), "button");

    [HarmonyPatch(nameof(GearSlot.OnClick))]
    [HarmonyPrefix]
    private static bool OnClickPrefix(GearSlot __instance)
    {
        if (!HeavyLoadoutService.IsEnabled || __instance == null)
            return true;

        IUpgradable gear = __instance.Gear;
        if (gear == null || gear.GearType != GearType.Heavy)
            return true;

        int slot = SlotField != null ? (int)SlotField.GetValue(__instance) : -1;
        var button = ButtonField?.GetValue(__instance) as DefaultButton;
        if (button == null)
            return true;

        // Right-click → inspect (vanilla).
        if (button.LastPressButton == PointerEventData.InputButton.Right)
            return true;

        if (button.LastPressButton != PointerEventData.InputButton.Left)
            return true;

        // Locked gear in list: let vanilla error / unlock UI.
        if (!PlayerData.GetGearData(gear).IsUnlocked && slot < 0)
            return true;

        // List tile only (slot < 0).
        if (slot < 0)
        {
            HeavyLoadoutService.SelectOrToggleHeavy(gear);
            return false;
        }

        return true;
    }

    /// <summary>
    /// Show Equip / Clear binding for unlocked heavies in the list.
    /// </summary>
    [HarmonyPatch(nameof(GearSlot.GetPrimaryBinding))]
    [HarmonyPostfix]
    private static void GetPrimaryBindingPostfix(
        GearSlot __instance,
        ref bool __result,
        ref InputAction binding,
        ref string label)
    {
        if (!HeavyLoadoutService.IsEnabled || __instance?.Gear == null)
            return;

        if (__instance.Gear.GearType != GearType.Heavy)
            return;

        int slot = SlotField != null ? (int)SlotField.GetValue(__instance) : -1;
        if (slot >= 0)
            return;

        if (!PlayerData.GetGearData(__instance.Gear).IsUnlocked)
            return;

        binding = PlayerInput.Controls.Menu.Click;
        bool isSelected = HeavyLoadoutService.IsLoadoutHeavy(__instance.Gear);
        label = isSelected ? "Clear" : TextBlocks.GetString("equip");
        if (string.IsNullOrEmpty(label) || label == "equip")
            label = isSelected ? "Clear" : "Equip";
        __result = true;
    }
}

/// <summary>
/// Apply loadout heavy after gear menu / showcase close.
/// </summary>
[HarmonyPatch]
internal static class GearSelectionWindowPatch
{
    [HarmonyPatch(typeof(GearSelectionWindow), "OnCloseCallback")]
    [HarmonyPostfix]
    private static void OnClosePostfix()
    {
        if (!HeavyLoadoutService.IsEnabled)
            return;

        var player = Player.LocalPlayer;
        if (player == null || !player.IsOwner || !player.IsGearInitialized)
            return;

        HeavyLoadoutService.ScheduleApply(player);
    }

    [HarmonyPatch(typeof(ShowcaseGearSelectWindow), "OnCloseCallback")]
    [HarmonyPostfix]
    private static void ShowcaseClosePostfix()
    {
        if (!HeavyLoadoutService.IsEnabled)
            return;

        var player = Player.LocalPlayer;
        if (player == null || !player.IsOwner || !player.IsGearInitialized)
            return;

        HeavyLoadoutService.ScheduleApply(player, delayFrames: 2);
    }
}

/// <summary>
/// Spawn / clear hooks for the stored slot.
/// </summary>
[HarmonyPatch]
internal static class PlayerGearPatches
{
    [HarmonyPatch(typeof(Player), "OnAllGearSpawned_ClientRpc")]
    [HarmonyPostfix]
    private static void OnAllGearSpawnedPostfix(Player __instance)
    {
        if (!HeavyLoadoutService.IsEnabled)
            return;

        if (__instance == null || !__instance.IsOwner || !__instance.IsGearInitialized)
            return;

        HeavyLoadoutService.ScheduleApply(__instance, delayFrames: 2);
    }

    [HarmonyPatch(typeof(Player), "SpawnGear_ClientRpc")]
    [HarmonyPostfix]
    private static void SpawnGearClientPostfix(Player __instance, int slot)
    {
        if (!HeavyLoadoutService.IsEnabled || __instance == null || !__instance.IsOwner)
            return;

        if (slot != HeavyLoadoutService.StoredGearIndex)
            return;

        if (__instance.Gear == null || slot >= __instance.Gear.Length)
            return;

        IGear gear = __instance.Gear[slot];
        if (gear != null)
            HeavyLoadoutService.EnsureStoredHudVisible(__instance, gear);
    }

    [HarmonyPatch(typeof(Player), nameof(Player.DropStoredGear))]
    [HarmonyPostfix]
    private static void DropStoredPostfix(Player __instance)
    {
        if (__instance == null || !__instance.IsOwner)
            return;

        HeavyLoadoutService.OnStoredCleared(__instance);
    }

    [HarmonyPatch(typeof(Player), nameof(Player.OnGearRemoved))]
    [HarmonyPostfix]
    private static void OnGearRemovedPostfix(Player __instance, IGear gear)
    {
        if (__instance == null || !__instance.IsOwner || gear == null)
            return;

        if (__instance.Gear != null &&
            __instance.Gear.Length > HeavyLoadoutService.StoredGearIndex &&
            __instance.Gear[HeavyLoadoutService.StoredGearIndex] == null)
        {
            HeavyLoadoutService.OnStoredCleared(__instance);
        }
    }

    [HarmonyPatch(typeof(Player), "OnStoredGearRemoved")]
    [HarmonyPostfix]
    private static void OnStoredGearRemovedPostfix(Player __instance)
    {
        if (__instance == null || !__instance.IsOwner)
            return;

        HeavyLoadoutService.OnStoredCleared(__instance);
    }

    [HarmonyPatch(typeof(Player), nameof(Player.ReplaceStoredGear))]
    [HarmonyPostfix]
    private static void ReplaceStoredPostfix(Player __instance, IGear gear)
    {
        if (__instance == null || !__instance.IsOwner)
            return;

        HeavyLoadoutService.OnReplaceStored(__instance, gear);
    }
}
