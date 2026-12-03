# Stage 01 — Earth territory foundation

## Design and invariants
- Planet discovered by actual EarthLike generator subtype and persistent entity ID, not absolute world coordinates. Single EarthLike supported in this test. Deep-space classification is a provisional radial cutoff of maximum radius plus 10 km.
- Eight deterministic Fibonacci sphere seeds; dot-product Voronoi classification with lowest ID tie-break. Pairwise great-circle bisectors clipped by every competing half-space, using exact angular intersection cuts. The map and live crossing detector use the same authoritative classifier. Adjacent arcs are shared, not duplicated per territory.
- Actual all-NPC faction IDs assigned in coherent groups. Target 3 major hostile, 2 secondary hostile, 2 friendly and 1 neutral. A lone hostile fills both hostile quotas. If there are no friendly factions, neutral factions may fill peaceful slots. No diplomatic changes or invented faction IDs. Missing faction candidates result in unassigned slots; existing assignments do not silently change when diplomacy changes.
- HQ candidate search bounded to 96 candidates per assigned territory, at most 2 per simulation update. Survey checks territorial boundary clearance, approximate 50 m square terrain variation and 500 m separation from known grid origins and other planned HQs. It does not check exact prefab collision or voxel excavations. Missing HQ is explicit, never fabricated. Strategic designation is one valid HQ per hostile faction.
- Persist seed directions, planet identity/radius/centre, assignments and HQ plans in world sandbox XML. Invalid saves halt rather than regenerate. Save/reload testing remains mandatory.
- Local wall cache uses analytical angular-cap clipping to avoid walking every planetary segment. 50 m base segments, adaptive 3 m terrain deviation with max recursion depth 3; 150 m height, 3 km draw radius, four new segments/update and max 1800 quads per draw. Rendering follows generated surface, not necessarily player-dug caves. No physical entities or collision. Material Square is an existing vanilla transparent material; visual behaviour requires runtime validation.
- UI uses native MyModScreen, screen sprites/text; 128 x 64 cached political classifications, row runs and border pixels. Not a terrain imagery map. Faction names/colours and HQ planning status are shown; hostile HQ locations not displayed on the map (explicit developer survey commands can reveal saved plans).
- Logging on lifecycle, initialization, region changes, map open/draw and renderer exceptions. Chat/keyboard diagnostics independent of campaign readiness. A renderer failure does not invalidate political data.

## Source/API references
https://keensoftwarehouse.github.io/SpaceEngineersModAPI/api/Sandbox.Game.Entities.MyPlanet.html
https://keensoftwarehouse.github.io/SpaceEngineersModAPI/api/VRage.Game.ModAPI.IMyFaction.html
https://keensoftwarehouse.github.io/SpaceEngineersModAPI/api/VRage.Game.ModAPI.IMyFactionCollection.html
https://keensoftwarehouse.github.io/SpaceEngineersModAPI/api/VRage.Game.MyTransparentGeometry.html
https://keensoftwarehouse.github.io/SpaceEngineersModAPI/api/Sandbox.ModAPI.MyModScreen.html
https://keensoftwarehouse.github.io/SpaceEngineersModAPI/api/Sandbox.ModAPI.MyScreenSpaceSprite.html
https://keensoftwarehouse.github.io/SpaceEngineersModAPI/api/Sandbox.ModAPI.MyScreenSpaceText.html

## Static reference geometry check (independent JS implementation, not C# runtime)
{
  "territories": 8,
  "uniqueEdges": 18,
  "arcPieces": 22,
  "tripleVertices": 12,
  "arcSamples": 2222,
  "coverageSamples": 100000,
  "cellCounts": [
    11804,
    12843,
    13080,
    12276,
    12274,
    13079,
    12847,
    11797
  ],
  "crossings": 22
}
All sampled arc points tie their two owners and are not dominated by a third seed. Each arc midpoint classifies into opposite expected regions on either side. 18 unique neighbour edges and 12 triple junctions. All 100,000 approximately equal-area sample directions classified. No game compilation or execution claimed.

## Runtime acceptance (not yet executed)
1. Enable local mod in offline EarthLike world, Economy on. Confirm [MES-Conquest] LOAD DATA, BEFORE START, FIRST UPDATE and READY in SpaceEngineers.log. Check green startup notice.
2. Admin Controls / Write diagnostics to log: report eight regions, actual faction counts, assigned count, HQ count and shortfalls. Inspect log REGION records for unique IDs and one primary faction if hostiles exist.
3. Ctrl+Shift+Q: native map draws and Escape closes. Map first-draw log present.
4. /cq border: confirm CQ Nearest border appears in the GPS tab and on the HUD without copying coordinates. Run the command again from another location; the same waypoint should move, without duplicates. Approach from both sides in a rover and aircraft. At <=3 km and near ground the translucent wall should be visible. Check quads count and no renderer failure. Controls / Territory border walls hides/restores wall.
5. Cross border: notification matches the map. No collision. Verify different relationship colors. Inspect mountainous terrain and junctions for gaps.
6. Save/reload: compare REGION records, identical political boundaries and HQ plans. No regeneration. Confirm FPS and simulation speed against baseline.
7. Record any compile errors, missing factions, unsurveyed HQs or material errors. Do not advance to physical HQ spawning until this foundation passes.

## Explicit non-goals
No imported assets, prefab instantiation, actual ownership transfers, faction-wide conquest, combat, NPC AI or encounter suppression. Native factions remain independently controlled by the game. Stage 01 is geographic planning and visualization, not a finished campaign.

## Border visibility acceptance
- Approach an existing wall from both sides in daylight and darkness. Expect saturated relationship colors, three bright bands and translucent terrain-following fill. Confirm the label names the territory on the other side, includes actual tag/name (or Unclaimed), region, relation and distance. Camera projection uses window pixel conversion rather than safe-area normalization assumptions. Labels are limited to one on-screen candidate within 2.2 km, with no terrain occlusion test; they are navigational HUD annotations, not physical signage. Wall toggle hides both. Geometry still caps total successful quad submissions at 1800 per draw, including all bands. Nearest cached pieces are prioritized. Verify frame rate and appearance in-game; no runtime validation performed for this revision.

## HQ navigation acceptance
- `/cq hqs` creates all valid HQ GPS markers, reports totals in chat, and logs all eight regions with owner and streaming status.
- `/cq hq` and Ctrl+Shift+F7 select the actual current territory at invocation; explicit `/cq hq 04` selects that region without requiring the player to stand in it. Invalid IDs and missing HQ plans create no markers.
- A valid plan creates a persistent HUD-visible native GPS at the exact saved HQ position, with region ID, faction tag, strategic designation where applicable, and current diplomatic color. Repeated invocation refreshes the same region marker; distinct regions can have separate markers.
- `/cq hq clear` removes only markers with the exact Conquest HQ ownership description for a valid region, preserving personal GPS and CQ Nearest border. GPS conflicts with unrelated entries are reported rather than overwritten.
- Verify save/reload and existing border GPS behavior. No campaign records are changed. This is a developer-only survey feature by design for Stage 01 offline testing; not a future intelligence-unlock mechanism. Game runtime acceptance of these new commands remains pending.
