# Frontier campaign — Stage 01: world initialization and faction territories
Proposed implementation contract; not runtime implementation. CoreRuleset.md v0.2 is the strategic design basis.

## Acceptance
Create a fresh offline Star System world with Economy enabled. MES/AiEnabled may be installed. After faction registration, Ctrl+Shift+Q shows one planetary conquest map with distinct small connected holdings for every eligible registered faction, mostly unclaimed terrain, actual faction names/tags, diplomatic relations and faction list. System scope lists real bodies; only EarthLike campaign is initialized in this milestone. No economy, combat, construction, or physical spawning required yet.

## Current code evidence
FactionRegistry.Assign allocates 3+2+2+1 slots to at most four selected factions. Refresh filters by IsEveryoneNpc and nonzero FounderId; assignment is once, first qualifying frame 361. Later registrants are ignored. SphericalTerritories.Count is fixed at 8; BuildBorders computes global Voronoi boundaries. CampaignData, CampaignStorage, HQ lifecycle, capture/victory, borders, map, GPS and diagnostics assume region identity/count. Increasing Count or adding a competing map does not solve ownership.

## Proposed foundation
- Discover native faction IDs, tags, names, NPC classification and diplomatic relation. Include eligible registered NPC factions regardless of hostility; no fixed quotas or FounderId-only exclusion. Inventory all factions with explicit exclusions/reasons, including any configured wildlife/nonterritorial policy. MES/AiEnabled alone do not guarantee additional factions. Stabilize initial discovery with bounded configurable wait, reconcile later registration without evicting existing holdings. Player faction/independent participation needs explicit initial claim rules; do not force faction creation.
- Six 64x64 cubed-sphere faces (24,576 cells), proposed and tunable. Immutable cell IDs and reciprocal four-edge adjacency across seams; deterministic direction mapping and tie-breaks. Accurate reference-sphere area by solid angle. Mutable faction owner ID, zero unclaimed. Frontiers only between different owners. One ownership source for UI, hit testing, statistics and future world border rendering.
- Initial proposal: 5–7 adjacent cells per faction, well-separated deterministic seeds, connected growth and no overlap; reserve majority unclaimed. Show pending placement or capacity issues explicitly. One strategic colony anchor per participant, not a physical HQ until the next milestone; strategic surface feasibility is distinct from prefab site survey. Persist positions on reload and allocate late arrivals from unclaimed land only.
- Versioned save: body identity, radius/centre, topology version/resolution, faction registry, cell owners, colony anchors and initialization/reconciliation state. Validate before commit. No automatic V1 reset or destructive migration; design legacy policy before changing runtime. Preserve native player property.
- Reuse the Warfare 3 window, equirectangular projection, adaptive generated texture and immediate political baseline. Distinct stable faction colors, relation shown separately; unclaimed neutral visual background. Faction-oriented scrollable/paged list and selection of owner, area, colony anchor and relation. No fabricated economic stats. Keep single system map and controls; adapt obsolete fixed-region actions to supported capabilities.

## Implementation and verification
1. Establish faction discovery/eligibility and diagnostic inventory, including registration timing and late arrivals.
2. Build and verify topology, mutable ownership, placement and persistence. Reference tests: reciprocal seam adjacency, connected graph, area sum 4pi, reproducibility, nonoverlap, late join and empty pool.
3. Replace fixed-region map and sidebar consumers with ownership-driven rendering, faction selection and area totals, preserving zoom/pan and immediate visibility. Verify hit tests at seams/poles. Remove fixed-eight assumptions from active new-world runtime. Disable legacy HQ creation/capture/victory for frontier campaigns until replacements are integrated, rather than running competing ownership simulations.
4. Fresh-world runtime acceptance native-only and with dependencies, faction inventory versus placement, majority unclaimed, reload stability, no unauthorized grid changes. Check screenshot/log before next stage.

## Later milestones
02 starting HQ asset catalogue and colony materialization; 03 clock/ledger; 04 infrastructure and project capacity; 05 expansion; 06 diplomacy; 07 military production/operations and MES/AiEnabled integration; 08 multi-body/system conquest. Validate each in game. Proposed resolution, size and eligibility policy remain tunable. No gameplay code changed by this specification.

References: https://keensoftwarehouse.github.io/SpaceEngineersModAPI/api/VRage.Game.ModAPI.IMyFactionCollection.html ; https://spaceengineers.wiki.gg/wiki/NPC_Factions ; https://spaceengineers.wiki.gg/wiki/Modding/Reference/SBC/FactionType_Definition ; https://spaceengineers.wiki.gg/wiki/Economy
