# Changelog

## 1.0.0

- Initial release integrating LoadoutHeavy + HeavyAmmoRegen
- Loadout heavy: select in gear menu, spawn into stored slot, reapply after temporary pickups
- Ammo regen: other weapons’ damage refills heavy magazine ammo
- Heavy Focus: enable vanilla Focus binding on heavies so upgrade drops can skew toward them
- Integrated **HeavySelectionExpansion**
- Heavy crate `WeaponSelectWindow`: vertical layout, clip, and scroll when many heavies unlock
- ScrollArea null-guard (Menu/ScrollWheel NRE after UI teardown)
- Config: `Selection UI` → `Enable Feature` (default on; null-guard always on)
