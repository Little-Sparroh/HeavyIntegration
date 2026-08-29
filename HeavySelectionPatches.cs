using System;
using System.Collections.Generic;
using HarmonyLib;

namespace HeavyIntegration;

/// <summary>
/// Vanilla ScrollArea.Scroll NREs when scrollBar is missing/destroyed but
/// Menu/ScrollWheel is still subscribed (common after UI teardown).
/// Always on — harmless safety fix.
/// </summary>
[HarmonyPatch(typeof(ScrollArea), "Scroll")]
internal static class ScrollAreaNullGuard
{
    [HarmonyPrefix]
    private static bool Prefix(ScrollArea __instance)
    {
        try
        {
            if (__instance == null)
                return false;

            var bar = Traverse.Create(__instance).Field("scrollBar").GetValue<ScrollBar>();
            if (bar == null)
                return false;

            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>
/// WeaponSelectWindow.Setup lists all unlocked heavies and instantiates extra
/// GearSlots when count exceeds the prefab list, but never lays them out or
/// enables scrolling — extras clip past the menu. Postfix fixes that.
/// </summary>
[HarmonyPatch(typeof(WeaponSelectWindow), nameof(WeaponSelectWindow.Setup))]
internal static class WeaponSelectWindowSetupPatch
{
    [HarmonyPrefix]
    private static bool Prefix(WeaponSelectWindow __instance, GearType type)
    {
        if (ConfigManager.SelectionUiEnabled == null || !ConfigManager.SelectionUiEnabled.Value)
            return true;

        try
        {
            if (__instance == null)
                return false;

            var slots = Traverse.Create(__instance).Field("gearSlots").GetValue<List<GearSlot>>();
            if (slots == null || slots.Count == 0 || slots[0] == null)
            {
                HeavyIntegrationPlugin.Log?.LogWarning(
                    "WeaponSelectWindow has no gearSlots prefab — skipping Setup.");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            HeavyIntegrationPlugin.Log?.LogDebug($"WeaponSelectWindow Setup prefix: {ex.Message}");
            return true;
        }
    }

    [HarmonyPostfix]
    private static void Postfix(WeaponSelectWindow __instance, GearType type)
    {
        if (ConfigManager.SelectionUiEnabled == null || !ConfigManager.SelectionUiEnabled.Value)
            return;

        try
        {
            if (__instance == null)
                return;

            var slots = Traverse.Create(__instance).Field("gearSlots").GetValue<List<GearSlot>>();
            if (slots == null || slots.Count == 0)
                return;

            int unlocked = CountUnlockedOfType(type);
            if (unlocked < 0)
                return;

            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i] == null || slots[i].gameObject == null)
                    continue;

                slots[i].gameObject.SetActive(i < unlocked);
            }

            if (unlocked <= 0)
                return;

            WeaponSelectOverflow.Apply(__instance, slots, unlocked);
        }
        catch (Exception ex)
        {
            HeavyIntegrationPlugin.Log?.LogDebug($"WeaponSelectWindow Setup postfix: {ex.Message}");
        }
    }

    private static int CountUnlockedOfType(GearType type)
    {
        try
        {
            var list = new List<IUpgradable>(16);
            GearSelectionWindow.GetSortedUnlockedGear(list, type);
            int unlocked = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].GearType == type)
                    unlocked++;
            }

            return unlocked;
        }
        catch
        {
            return -1;
        }
    }
}
