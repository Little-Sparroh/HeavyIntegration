using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using Pigeon.Movement;
using UnityEngine;

namespace HeavyIntegration;

/// <summary>
/// Owns loadout-heavy selection and keeps it in Player.Gear[5] (Stored / SelectedGearSlot 6).
/// World pickups may temporarily replace the stored slot; we re-apply when cleared if configured.
/// </summary>
internal static class HeavyLoadoutService
{
    public const int StoredGearIndex = 5;
    public const int StoredSelectedSlot = 6;

    private static readonly FieldInfo GearHudsField =
        AccessTools.Field(typeof(Player), "gearHUDs");

    private static bool applyInProgress;
    private static int lastApplyFrame = -1;
    private static Coroutine pendingApply;

    /// <summary>
    /// True while we intentionally clear/replace the stored slot so drop hooks don't loop.
    /// </summary>
    internal static bool SuppressReapply;

    /// <summary>
    /// Gear ID we last successfully applied into the stored slot (0 if none / unknown).
    /// Used to detect temporary world overrides vs our managed heavy.
    /// </summary>
    private static int managedStoredId;

    public static bool IsEnabled =>
        ConfigManager.LoadoutEnabled != null && ConfigManager.LoadoutEnabled.Value;

    public static int SelectedHeavyId =>
        ConfigManager.HeavyGearId?.Value ?? 0;

    public static bool HasSelection => SelectedHeavyId != 0;

    public static void OnConfigReloaded()
    {
        var player = Player.LocalPlayer;
        if (player != null && player.IsOwner && player.IsGearInitialized)
            ScheduleApply(player);
    }

    public static IUpgradable ResolveSelectedHeavy()
    {
        int id = SelectedHeavyId;
        if (id == 0)
            return null;

        return ResolveGearById(id);
    }

    public static IUpgradable ResolveGearById(int id)
    {
        if (id == 0 || Global.Instance?.AllGear == null)
            return null;

        for (int i = 0; i < Global.Instance.AllGear.Length; i++)
        {
            IUpgradable g = Global.Instance.AllGear[i];
            if (g?.Info != null && g.Info.ID == id && g.GearType == GearType.Heavy)
                return g;
        }

        try
        {
            var data = PlayerData.GetGearData(id);
            if (data?.Gear != null && data.Gear.GearType == GearType.Heavy)
                return data.Gear;
        }
        catch
        {
            // ignored
        }

        return null;
    }

    public static bool IsLoadoutHeavy(IUpgradable gear)
    {
        if (gear == null || !HasSelection)
            return false;

        var prefab = gear.GetPrefab() ?? gear;
        return prefab.Info != null && prefab.Info.ID == SelectedHeavyId;
    }

    public static bool IsSamePrefab(IGear live, IUpgradable desired)
    {
        if (live == null || desired == null)
            return false;

        var livePrefab = live.Prefab ?? (IUpgradable)live;
        var desiredPrefab = desired.GetPrefab() ?? desired;

        if (ReferenceEquals(livePrefab, desiredPrefab))
            return true;

        if (livePrefab?.Info != null && desiredPrefab?.Info != null)
            return livePrefab.Info.ID == desiredPrefab.Info.ID;

        return false;
    }

    private static int GetPrefabId(IGear gear)
    {
        if (gear == null)
            return 0;

        var prefab = gear.Prefab ?? (IUpgradable)gear;
        return prefab?.Info?.ID ?? 0;
    }

    /// <summary>
    /// Left-click select / toggle from the heavy list.
    /// Clicking the already-selected heavy clears the loadout heavy (empty allowed).
    /// </summary>
    public static void SelectOrToggleHeavy(IUpgradable gear)
    {
        if (!IsEnabled || gear == null || gear.GearType != GearType.Heavy)
            return;

        if (!PlayerData.IsGearUnlocked(gear))
        {
            HeavyIntegrationPlugin.Log?.LogInfo("Cannot set locked heavy as loadout heavy.");
            return;
        }

        var prefab = gear.GetPrefab() ?? gear;
        int id = prefab.Info?.ID ?? 0;
        if (id == 0)
            return;

        if (SelectedHeavyId == id)
        {
            ConfigManager.SetHeavyGearId(0);
            HeavyIntegrationPlugin.Log?.LogInfo("Cleared loadout heavy.");
        }
        else
        {
            ConfigManager.SetHeavyGearId(id);
            HeavyIntegrationPlugin.Log?.LogInfo(
                $"Loadout heavy set to '{prefab.Info?.APIName ?? prefab.Info?.Name}' (id={id}).");
        }

        var player = Player.LocalPlayer;
        if (player != null && player.IsOwner && player.IsGearInitialized)
            ScheduleApply(player);
    }

    public static void ScheduleApply(Player player, int delayFrames = 1)
    {
        if (player == null || !player.IsOwner)
            return;

        if (pendingApply != null)
        {
            try
            {
                player.StopCoroutine(pendingApply);
            }
            catch
            {
                // ignored
            }

            pendingApply = null;
        }

        pendingApply = player.StartCoroutine(ApplyAfterFrames(player, delayFrames));
    }

    private static IEnumerator ApplyAfterFrames(Player player, int delayFrames)
    {
        for (int i = 0; i < delayFrames; i++)
            yield return null;

        pendingApply = null;
        TryApply(player);
    }

    public static void TryApply(Player player)
    {
        if (!IsEnabled || player == null || !player.IsOwner || !player.IsGearInitialized)
            return;

        if (applyInProgress)
            return;

        if (Time.frameCount == lastApplyFrame)
            return;

        if (Global.Instance?.AllGear == null)
            return;

        if (player.Gear == null || player.Gear.Length <= StoredGearIndex)
            return;

        applyInProgress = true;
        lastApplyFrame = Time.frameCount;

        try
        {
            IUpgradable desired = ResolveSelectedHeavy();
            IGear current = player.Gear[StoredGearIndex];
            int currentId = GetPrefabId(current);

            // Empty selection: clear only if stored still holds our managed heavy.
            if (desired == null)
            {
                if (current != null && managedStoredId != 0 && currentId == managedStoredId)
                    ClearStoredManaged(player);
                else if (current == null)
                    managedStoredId = 0;
                return;
            }

            if (!PlayerData.IsGearUnlocked(desired))
            {
                HeavyIntegrationPlugin.Log?.LogWarning(
                    $"Loadout heavy id={SelectedHeavyId} is not unlocked — skip apply.");
                return;
            }

            // Temporary world pickup occupies stored: leave it alone until dropped.
            if (current != null &&
                !IsSamePrefab(current, desired) &&
                (managedStoredId == 0 || currentId != managedStoredId))
            {
                return;
            }

            if (IsSamePrefab(current, desired))
            {
                managedStoredId = desired.Info.ID;
                EnsureStoredHudVisible(player, current);
                return;
            }

            int allGearIndex = Array.IndexOf(Global.Instance.AllGear, desired);
            if (allGearIndex < 0)
                allGearIndex = FindAllGearIndexById(desired.Info.ID);

            if (allGearIndex < 0)
            {
                HeavyIntegrationPlugin.Log?.LogWarning(
                    $"Loadout heavy '{desired.Info?.APIName}' not found in AllGear.");
                return;
            }

            bool despawn = current != null;
            SuppressReapply = true;
            try
            {
                // Non-networked stored holdables use ReplaceStoredGear — drop first.
                if (current != null)
                {
                    bool networked = false;
                    try
                    {
                        networked = current.AsNetworkBehaviour() != null;
                    }
                    catch
                    {
                        networked = false;
                    }

                    if (!networked)
                    {
                        try
                        {
                            player.DropStoredGear();
                            despawn = false;
                        }
                        catch (Exception ex)
                        {
                            HeavyIntegrationPlugin.Log?.LogWarning($"DropStoredGear before apply: {ex.Message}");
                        }
                    }
                }

                player.SpawnGear_ServerRpc(StoredGearIndex, allGearIndex, equip: false, despawn: despawn);
                managedStoredId = desired.Info.ID;
                HeavyIntegrationPlugin.Log?.LogInfo(
                    $"Spawned loadout heavy '{desired.Info?.APIName}' into stored slot.");
            }
            finally
            {
                SuppressReapply = false;
            }

            ScheduleHudRefresh(player);
        }
        catch (Exception ex)
        {
            HeavyIntegrationPlugin.Log?.LogError($"Apply loadout heavy failed: {ex}");
        }
        finally
        {
            applyInProgress = false;
        }
    }

    /// <summary>
    /// Called when stored gear is removed/dropped. Re-apply loadout heavy if configured.
    /// </summary>
    public static void OnStoredCleared(Player player)
    {
        if (SuppressReapply || !IsEnabled)
            return;

        managedStoredId = 0;

        if (ConfigManager.ReapplyAfterDrop == null || !ConfigManager.ReapplyAfterDrop.Value)
            return;

        if (player == null || !player.IsOwner || !HasSelection)
            return;

        ScheduleApply(player, delayFrames: 2);
    }

    /// <summary>
    /// World pickup entered stored — mark as temporary override (not managed).
    /// </summary>
    public static void OnReplaceStored(Player player, IGear gear)
    {
        if (player == null || !player.IsOwner)
            return;

        int id = GetPrefabId(gear);
        if (id != 0 && id == SelectedHeavyId)
            managedStoredId = id;
        else
            managedStoredId = 0; // temporary override
    }

    private static void ClearStoredManaged(Player player)
    {
        SuppressReapply = true;
        try
        {
            IGear current = player.Gear[StoredGearIndex];
            if (current != null)
            {
                bool networked = false;
                try
                {
                    networked = current.AsNetworkBehaviour() != null;
                }
                catch
                {
                    networked = false;
                }

                if (networked)
                    player.DespawnGear_ServerRpc(StoredGearIndex);
                else
                    player.DropStoredGear();
            }
        }
        catch (Exception ex)
        {
            HeavyIntegrationPlugin.Log?.LogWarning($"Clear stored loadout heavy: {ex.Message}");
        }
        finally
        {
            managedStoredId = 0;
            SuppressReapply = false;
        }

        SetStoredHudActive(player, false);
    }

    private static int FindAllGearIndexById(int id)
    {
        if (Global.Instance?.AllGear == null)
            return -1;

        for (int i = 0; i < Global.Instance.AllGear.Length; i++)
        {
            var g = Global.Instance.AllGear[i];
            if (g?.Info != null && g.Info.ID == id)
                return i;
        }

        return -1;
    }

    private static void ScheduleHudRefresh(Player player)
    {
        player.StartCoroutine(HudRefreshNextFrame(player));
    }

    private static IEnumerator HudRefreshNextFrame(Player player)
    {
        yield return null;
        yield return null;

        if (player == null || player.Gear == null || player.Gear.Length <= StoredGearIndex)
            yield break;

        IGear stored = player.Gear[StoredGearIndex];
        if (stored != null)
            EnsureStoredHudVisible(player, stored);
    }

    internal static void EnsureStoredHudVisible(Player player, IGear gear)
    {
        if (player == null || gear == null)
            return;

        try
        {
            var huds = GearHudsField?.GetValue(player) as EquippableHUDOverlay[];
            if (huds == null || huds.Length < 3 || huds[2] == null)
                return;

            if (!huds[2].gameObject.activeSelf)
                huds[2].gameObject.SetActive(true);

            huds[2].Setup(gear, huds[2].BasePos);
        }
        catch (Exception ex)
        {
            HeavyIntegrationPlugin.Log?.LogWarning($"Stored HUD setup failed: {ex.Message}");
        }
    }

    private static void SetStoredHudActive(Player player, bool active)
    {
        try
        {
            var huds = GearHudsField?.GetValue(player) as EquippableHUDOverlay[];
            if (huds == null || huds.Length < 3 || huds[2] == null)
                return;

            huds[2].gameObject.SetActive(active);
        }
        catch
        {
            // ignored
        }
    }
}
