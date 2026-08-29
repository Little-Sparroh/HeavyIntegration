using System;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Pigeon.Movement;
using UnityEngine;

namespace HeavyIntegration;

/// <summary>
/// How the game identifies heavies:
///   IUpgradable.GearType == GearType.Heavy
/// (see IUpgradable.CanEquipInGearSelect — heavies are excluded from normal equip UI).
///
/// Vanilla damage→ammo only credits Gear[0]/Gear[1]. Heavies may live in other slots
/// (or as held gear), and AddAmmoFromDamage often no-ops for them. We scan the full
/// loadout and grant magazine ammo to every other equipped heavy.
/// </summary>
public static class HeavyAmmoRegenPatch
{
    private const float VanillaConversionFactor = 0.015f;
    private static bool loggedLoadout;
    private static bool loggedGrant;

    public static void Apply(Harmony harmony, BepInEx.Logging.ManualLogSource log)
    {
        MethodInfo onDamaged = AccessTools.Method(typeof(Player), "OnDamagedTarget");
        if (onDamaged == null)
        {
            log.LogError("Could not find Player.OnDamagedTarget — heavy ammo regen disabled.");
            return;
        }

        harmony.Patch(
            onDamaged,
            postfix: new HarmonyMethod(typeof(HeavyAmmoRegenPatch), nameof(OnDamagedTargetPostfix)));

        log.LogInfo($"Patched {onDamaged.DeclaringType.Name}.{onDamaged.Name} for heavy ammo regen.");
    }

    // Harmony copies in-params; do not use the `in` keyword here.
    private static void OnDamagedTargetPostfix(Player __instance, DamageCallbackData data)
    {
        try
        {
            if (ConfigManager.AmmoRegenEnabled == null || !ConfigManager.AmmoRegenEnabled.Value)
                return;

            if (__instance == null || !__instance || !__instance.IsOwner)
                return;

            if (data.source == null || data.damageData.damage <= 0f)
                return;

            float multiplier = ConfigManager.RegenMultiplier?.Value ?? 1f;
            if (multiplier <= 0f)
                return;

            IGear[] gear = __instance.Gear;
            if (gear == null || gear.Length == 0)
                return;

            if (!loggedLoadout)
            {
                loggedLoadout = true;
                LogFullLoadout(__instance, gear, data.damageData.damage);
            }

            // Resolve the damaging weapon (gun, bullet parent, etc.).
            IWeapon sourceWeapon = ResolveWeapon(data.source);
            if (sourceWeapon == null)
                return;

            // Only player-owned loadout weapons (or their children) should generate ammo.
            if (!IsPlayerLoadoutWeapon(__instance, gear, sourceWeapon))
                return;

            float conversion = __instance.upgradeVariables.ammoConversionMultiplier;
            if (conversion <= 0f)
                conversion = 1f;

            float efficiency = sourceWeapon.GunData.ammoGenerationEfficiency;
            if (efficiency <= 0f)
                efficiency = 1f;

            float density = data.damageData.damage
                * efficiency
                * VanillaConversionFactor
                * conversion
                * multiplier;

            float maxDensity = 200f * VanillaConversionFactor * conversion * multiplier;
            if (density > maxDensity)
                density = maxDensity;

            if (density <= 0f)
                return;

            // Credit every equipped heavy except the one that dealt the damage.
            for (int i = 0; i < gear.Length; i++)
            {
                if (gear[i] is Gun heavy && IsHeavy(heavy) && !IsSameWeapon(heavy, sourceWeapon))
                    TryGrantMagAmmo(heavy, density);
            }

            // Held / temporary gear (SelectedGearSlot < 0).
            if (__instance.HeldGear is Gun held && IsHeavy(held) && !IsSameWeapon(held, sourceWeapon))
                TryGrantMagAmmo(held, density);
        }
        catch (Exception ex)
        {
            HeavyIntegrationPlugin.Log.LogError($"Heavy ammo regen error: {ex}");
        }
    }

    /// <summary>Canonical heavy check used by the game (GearType enum on the prefab/instance).</summary>
    internal static bool IsHeavy(IGear gear)
    {
        if (gear == null)
            return false;

        // Primary path: serialized GearType on Gun/IGear.
        if (gear.GearType == GearType.Heavy)
            return true;

        // Prefab may carry the type if the instance was mis-copied.
        if (gear.Prefab != null && gear.Prefab.GearType == GearType.Heavy)
            return true;

        return false;
    }

    private static IWeapon ResolveWeapon(IDamageSource source)
    {
        for (IDamageSource s = source; s != null; s = s.ParentSource)
        {
            if (s is IWeapon weapon)
                return weapon;
        }

        return null;
    }

    private static bool IsPlayerLoadoutWeapon(Player player, IGear[] gear, IWeapon weapon)
    {
        if (weapon == null)
            return false;

        for (int i = 0; i < gear.Length; i++)
        {
            if (IsSameWeapon(gear[i], weapon))
                return true;
        }

        if (IsSameWeapon(player.HeldGear, weapon))
            return true;

        // Bullet/child sources: walk parents already done in ResolveWeapon; also accept
        // if the weapon's BaseSource/Parent chain hits the local player.
        if (weapon is IDamageSource ds)
        {
            IDamageSource bas = ds.GetBase();
            if (bas == player || bas is Player)
                return true;
        }

        return false;
    }

    private static bool IsSameWeapon(IGear gear, IWeapon weapon)
    {
        if (gear == null || weapon == null)
            return false;

        if (ReferenceEquals(gear, weapon))
            return true;

        if (gear is IWeapon gw && ReferenceEquals(gw, weapon))
            return true;

        return false;
    }

    private static void TryGrantMagAmmo(Gun heavy, float density)
    {
        if (heavy == null || !heavy)
            return;

        if (!heavy.IsOwner)
            return;

        float before = heavy.RemainingAmmo;
        float magSize = heavy.GunData.magazineSize;
        if (magSize <= 0f)
            return;

        // Percent / charge heavies still use magazineSize as the fill cap.
        if (before >= magSize)
            return;

        float add = Mathf.Min(density, magSize - before);
        if (add <= 0f)
            return;

        // Direct mag write — bypasses hasLimitedAmmo / dontRefillMagFromDamage / ammoCollectMultiplier.
        heavy.RemainingAmmo = before + add;

        if (ConfigManager.PlayAmmoSound != null &&
            ConfigManager.PlayAmmoSound.Value &&
            heavy.RemainingAmmo > before)
        {
            heavy.InvokeOnAmmoRefunded(heavy.RemainingAmmo - before);
        }

        if (!loggedGrant && heavy.RemainingAmmo > before)
        {
            loggedGrant = true;
            HeavyIntegrationPlugin.Log.LogInfo(
                $"Heavy ammo regen OK: +{heavy.RemainingAmmo - before:0.##} on {NameOf(heavy)} " +
                $"(GearType={heavy.GearType}, dens={density:0.###}, mag={heavy.RemainingAmmo:0.#}/{magSize}).");
        }
    }

    private static void LogFullLoadout(Player player, IGear[] gear, float sampleDamage)
    {
        var sb = new StringBuilder(256);
        sb.Append("Full loadout (heavy detect = GearType.Heavy):");
        for (int i = 0; i < gear.Length; i++)
            sb.Append(" [").Append(i).Append("]=").Append(Describe(gear[i]));

        if (player.HeldGear != null)
            sb.Append(" held=").Append(Describe(player.HeldGear));

        sb.Append(" sampleDmg=").Append(sampleDamage.ToString("0.#"));
        HeavyIntegrationPlugin.Log.LogInfo(sb.ToString());
    }

    private static string Describe(IGear gear)
    {
        if (gear == null)
            return "null";

        if (!(gear is Gun gun) || !gun)
            return $"{NameOf(gear)} type={gear.GearType} (not Gun)";

        return $"{NameOf(gun)} type={gun.GearType} heavy={IsHeavy(gun)} " +
               $"limited={gun.GunData.hasLimitedAmmo} noMagRefill={gun.dontRefillMagFromDamage} " +
               $"eff={gun.GunData.ammoGenerationEfficiency} mag={gun.RemainingAmmo:0.#}/{gun.GunData.magazineSize}";
    }

    private static string NameOf(IGear gear)
    {
        if (gear?.Info != null && !string.IsNullOrEmpty(gear.Info.APIName))
            return gear.Info.APIName;

        if (gear is Component c && c != null)
            return c.name;

        return gear?.GetType().Name ?? "null";
    }
}
