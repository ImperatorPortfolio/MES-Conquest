# Stage 02A — HQ exploration streaming

The supplied vanilla Prefabs.zip and SpawnGroups_PlanetaryEncounters.sbc were checked for five single-static-grid EarthLike installations. Native prefab IDs are referenced, not copied. Builder P3_ManufacturingFacility (min local Y -2), Miner P6_OreProcessingFacility (-3), Trader P9_RegionalHeadquarters (-4), Military P12_MilitaryWatchtower (-2), Pirate P15_PirateStronghold (-4). Factorum and unclassified factions use a military station proxy for this test; this is not a bespoke Factorum base.

## Lifecycle
- /cq hqs creates every existing surveyed HQ waypoint, with a single chat summary and detailed log.
- Existing saved coordinates and faction assignments are unchanged. Only locations with HasHeadquarters are eligible. No automatic resurvey of missing locations.
- Approach within 3 km (player or spectator camera): validate native definition, NPC founder, nearby occupancy and a 25-point footprint survey. Place on radial up with grid-origin offset from inspected local minimum Y. Greater than 6 m variation blocks spawn rather than blindly placing a base.
- One asynchronous request at a time; save pending guard before spawn. Native owner ID and faction share; preserve powered prefab configuration. Record returned grid ID. All grids are saved normally. Interrupted or unexpected missing grids are blocked, never blindly respawned.
- Beyond 5 km from the active observer (free spectator camera when applicable, otherwise player): static, wholly NPC-faction-owned and unconnected HQs with no nearby character/grid are serialized to a native grid object-builder snapshot before Close. Validate the round-trip and persist snapshot plus unload intent before closing; clear ID only after closure. Restore saved snapshot, not pristine prefab, within 3 km. Captured, linked, occupied and uncertain grids remain protected. Legacy fingerprint-retained sites are re-evaluated. /cq hqs logs specific retention reasons.
- No loot, capture or victory mechanics; no MES or AiEnabled API integration yet. Native weapons and terminal settings may operate. Native/other mod cleanup can remove a grid; it is then blocked. Native object-builder snapshots preserve serialized grid state; external NPC, mod and entity references are not guaranteed to restore. Do not use this exploration build as persistent player infrastructure.

## Acceptance (game required)
1. Back up existing save. Pull, reload, /cq hqs: verify all surveyed GPS markers and no duplicates. Missing sites are counted.
2. Approach one marker from >3 km. Verify static station, orientation, terrain contact, usable access and ownership; record SPAWN REQUEST and grid ID.
3. Travel >5 km without modifying the station. Verify UNLOAD REQUEST and DORMANT. Return and verify exactly one new station.
4. Save/reload while spawned; verify no duplicate. Change inventory or damage while retaining NPC ownership and leave: verify snapshot restoration preserves changes. Capture or connect the HQ and verify retained. Check /cq diag for active/pending/retained/blocked.
5. Test with MES and AiEnabled installed, without claiming their NPC logic is integrated. Inspect actual log on any error.

Native API references: IMyPrefabManager.SpawnPrefab(ownerId, callback), SpawningOptions.UseGridOrigin/UseOnlyWorldMatrix/SetAuthorship, IMyCubeGrid.ChangeGridOwnership, IMyGridGroups.GetGroup. Static source verification only; game compiler, callbacks, placement and FPS not tested here.

## Streaming regression correction
The old minimum-distance calculation pinned a base to the stationary engineer in spectator mode. The old fingerprint included inventory and live block state, so normal operation could set a permanent retained flag. The active observer now controls distance; actual player proximity (150 m), nearby characters/grids and group links still veto deletion. Existing saved HQs are re-evaluated without resetting territory data. Snapshot restore uses the native asynchronous object-builder creation API and fresh entity IDs. Snapshot data is stored in the campaign's world variable; no imported prefab copies. Restore and snapshot round-trip need game acceptance, especially with other mods. A failure is logged and fails closed instead of respawning fresh loot. Reference: https://keensoftwarehouse.github.io/SpaceEngineersModAPI/api/VRage.ModAPI.IMyEntities.html
