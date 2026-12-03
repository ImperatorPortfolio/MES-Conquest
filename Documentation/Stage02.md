# Stage 02A — HQ exploration streaming

The supplied vanilla Prefabs.zip and SpawnGroups_PlanetaryEncounters.sbc were checked for five single-static-grid EarthLike installations. Native prefab IDs are referenced, not copied. Builder P3_ManufacturingFacility (min local Y -2), Miner P6_OreProcessingFacility (-3), Trader P9_RegionalHeadquarters (-4), Military P12_MilitaryWatchtower (-2), Pirate P15_PirateStronghold (-4). Factorum and unclassified factions use a military station proxy for this test; this is not a bespoke Factorum base.

## Lifecycle
- /cq hqs creates every existing surveyed HQ waypoint, with a single chat summary and detailed log.
- Existing saved coordinates and faction assignments are unchanged. Only locations with HasHeadquarters are eligible. No automatic resurvey of missing locations.
- Approach within 3 km (player or spectator camera): validate native definition, NPC founder, nearby occupancy and a 25-point footprint survey. Place on radial up with grid-origin offset from inspected local minimum Y. Greater than 6 m variation blocks spawn rather than blindly placing a base.
- One asynchronous request at a time; save pending guard before spawn. Native owner ID and faction share; preserve powered prefab configuration. Record returned grid ID. All grids are saved normally. Interrupted or unexpected missing grids are blocked, never blindly respawned.
- Beyond 5 km from both player and camera: only unchanged, static, owner-matching, unconnected HQ with no nearby character/grid is eligible to close. Compare structural/ownership/paint/inventory fingerprint. Fuel/ammo use can cause conservative retention. No automatic removal of modified grids or uncertain states. Save unload intent before closing; clear ID only after closure.
- No loot, capture or victory mechanics; no MES or AiEnabled API integration yet. Native weapons and terminal settings may operate. Native/other mod cleanup can remove a grid; it is then blocked. Terminal setting changes not covered by the fingerprint may not be retained; do not use this exploration build as persistent player infrastructure.

## Acceptance (game required)
1. Back up existing save. Pull, reload, /cq hqs: verify all surveyed GPS markers and no duplicates. Missing sites are counted.
2. Approach one marker from >3 km. Verify static station, orientation, terrain contact, usable access and ownership; record SPAWN REQUEST and grid ID.
3. Travel >5 km without modifying the station. Verify UNLOAD REQUEST and DORMANT. Return and verify exactly one new station.
4. Save/reload while spawned; verify no duplicate. Change block/inventory/ownership and leave: verify retained. Check /cq diag for active/pending/retained/blocked.
5. Test with MES and AiEnabled installed, without claiming their NPC logic is integrated. Inspect actual log on any error.

Native API references: IMyPrefabManager.SpawnPrefab(ownerId, callback), SpawningOptions.UseGridOrigin/UseOnlyWorldMatrix/SetAuthorship, IMyCubeGrid.ChangeGridOwnership, IMyGridGroups.GetGroup. Static source verification only; game compiler, callbacks, placement and FPS not tested here.
