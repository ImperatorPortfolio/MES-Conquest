# MES: Conquest — Core ruleset v0.4 (proposed)
Design draft for review; not an approved runtime specification. Inspired by Total War: Shogun 2.

## Campaign
Each eligible faction starts with a small frontier enclosed by commissioned physical military outposts, a basic HQ and starting treasury; most land is unclaimed. The initial proposed grant is four frontier outposts plus the HQ; new holdings require actual constructed installations. No fixed eight-region partition. One strategic round per 60 minutes of active simulation by default (configurable; no offline catch-up initially). Rounds are economic and progress ticks, not action allowances. Factions act concurrently and may issue multiple valid orders; immediate diplomacy, construction commitments, trade and military orders need not wait for a round. Decisions depend on treasury, available construction/production capacity, committed forces, infrastructure, threats, neighbours and faction personality. Reevaluate on strategic ticks and relevant events; no omniscient free reinforcements.

## Economy
Proposed tuning values in SC, not existing vanilla/MES prices. Strategic NPC treasury is a persistent ledger, not automatic money minting into native player accounts. Income minus upkeep funds construction and production; assets in construction are paid for once and generate nothing until completed. Trade revenue requires an operational route, cargo capacity and trading endpoints; loss of a route or asset stops its income. No negative balance or duplicate payments.

| Installation | Cost | Gross income/round |
|---|---:|---:|
| Starting HQ | 0 (one initial grant) | 50,000 |
| Mining outpost | 250,000 | 100,000 |
| Refinery | 500,000 | 200,000 |
| Trading station | 750,000 | 300,000 |
| Industrial complex | 1,500,000 | 600,000 |
| Military outpost | 400,000 | 0 |
| Shipyard | 2,000,000 | 0 |

| Unit | Cost |
|---|---:|
| Infantry bot | 10,000 |
| Combat rover | 75,000 |
| Fighter | 150,000 |
| Freighter | 600,000 |
| Corvette | 1,500,000 |
| Frigate | 3,000,000 |
| Destroyer | 6,000,000 |
| Cruiser | 12,000,000 |

Mining outpost alone funds a freighter in six gross-income rounds before upkeep. Costs, upkeep, construction duration, starting treasury, route income and unit power are data-driven balance parameters.

## Orders and duration
Orders commit funds, facilities, workers or military forces atomically before starting. Multiple independent projects progress in parallel; projects competing for the same capacity queue or wait. Credits alone do not permit unlimited simultaneous construction. One shipyard can initially build one ship at a time; construction and colonisation capacity are separate, expandable capabilities. A project starts when its prerequisites and capacity are available, is paid once, and progresses only while its required capacity remains available. It first earns income on the next economic tick after completion. Persistent project state tracks owner, target, required capacity, committed cost, remaining work and status; cancellation, interruption and refunds must be explicit, not duplicate payments. Orders are event-driven; economic income/upkeep and scheduled progress use the common active simulation clock. Durations below are provisional, in strategic rounds.

| Order | Duration |
|---|---:|
| Declare war / propose peace | Immediate; peace requires acceptance |
| Commission a project / deploy existing forces | Immediate order, subject to prerequisites |
| Expand frontier | 1–3 |
| Mining outpost | 2 |
| Refinery | 3 |
| Headquarters upgrade | 4 |
| Deconstruct obsolete installation | 1–2 (size and available capacity) |
| Fighter | 1 |
| Freighter | 3 |
| Corvette | 5 |
| Destroyer | 10 |
| Attack / capture | Travel, logistics, combat and occupation determine completion |

Attack is an operation, not a single tick: commit available forces, travel, engage, resolve outcome, occupy if successful. Committed forces cannot participate in another operation simultaneously. A live battle is never auto-resolved simply because a round expires. Frontier claims remain pending until the physical frontier installation is commissioned and its boundary links pass validation; opposing claims use deterministic conflict resolution. All timers pause with the simulation; reload preserves progress.

## Frontiers and progression
Physical military installations are the authoritative frontier control points. Ordered links between registered, operational, same-faction military outposts enclose a simple spherical polygon (four outposts form a quadrilateral, five a pentagon, etc.). Interior bases do not automatically become boundary vertices. The HQ is a strategic centre, not a mandatory boundary point. Economic installations alone do not claim land. Use a spherical cell graph only as a derived spatial index for adjacency, area, map rendering and conflict checks; never award cells independently of valid physical infrastructure. Expansion adds commissioned frontier outposts and explicitly replaces existing boundary links with valid links to the new point; enforce a configurable maximum link range, noncrossing edges and no unapproved overlap. Pending or failed construction grants no territory. Loss/capture of a control point invalidates affected links; reclose only via legal links between surviving points, otherwise affected control becomes unsecured/contested. Capturing one outpost does not transfer an entire colony; enemy occupation requires successful operations. Exact link range, starting layout and contested-control rules are provisional. Growth upgrades from small outpost to fortified base, industrial centre and shipyard; production requires the relevant installation and time. Losses permanently remove assets. Factions can collapse when they lose their last viable territorial/strategic holding. Planetary victory is control of the planet or a defined negotiated victory; system campaign aggregates planetary and orbital holdings, not just EarthLike.

## Deconstruction and asset budgets
Deconstruction is a normal concurrent project, with construction/salvage capacity and an explicit completion event. Before retiring a redundant frontier fort, commission and verify its replacements and atomically commit the expanded valid boundary; the retired fort must no longer be required by any holding, defensive or logistics assignment. Retain or repurpose strategically useful interior installations. Never dismantle an active boundary vertex before a valid replacement frontier is committed. A failed or cancelled expansion leaves the original frontier intact.
A proposed salvage return of up to 25% of the asset's paid construction value, scaled down by recoverable condition and inventory, is credited once only after verified dismantling; initial free grants confer no construction-cost salvage. No simultaneous native material payout and strategic credit for the same recovered value. Retired assets cease upkeep, production, spawning and bot reinforcement; remove their verified owned grids/snapshots and dependent assets safely, retaining a lightweight tombstone for ID and transaction deduplication. No removal of player-owned/captured, occupied, attached, or otherwise protected grids; defer while nearby players, active combat or unresolved ownership make removal unsafe. Recheck ownership and protection at execution; failed cleanup remains pending, not falsely completed.
Keep separate configurable limits for total commissioned assets, pending construction and active physical grids/bots. Stream distant assets into verified persistent snapshots rather than destroying them; deconstruction permanently retires obsolete infrastructure. Use a bounded per-update materialization/cleanup budget, prioritizing proximity and active operations. The faction planner considers maintenance, strategic utility and remaining capacity before adding or retiring assets. No unlimited prefab accumulation; new orders wait if capacity or safe cleanup limits are reached. Exact upkeep, salvage rate, durations and budgets are tunable after profiling.

## Turn and execution
Round order: reconcile physical asset events, collect income/pay upkeep from assets operational at the tick boundary, advance active projects and operations, evaluate all factions against the same snapshot, validate and reserve costs/capacity for any number of feasible orders, resolve competing claims/operations deterministically, commit persistent state, materialize relevant changes. Between ticks, immediate orders and physical events enter the same authoritative event/commit path; they cannot bypass diplomacy, resource, capacity or ownership checks. New orders do not retroactively receive the elapsed round's progress. Persist the clock, project queues, commitments and operation state. Nearby combat is resolved in-game; distant combat is simulated using committed forces. Never resolve a live encounter twice. Actual player actions enter the same campaign outcome ledger; player construction and native credit transactions need separate integration design, not double charging. Preserve captured grids and native ownership. No unlimited encounters from the campaign.

## Architecture
Conquest owns strategic clock, faction state, economy, territory graph, diplomacy, decision-making, production and operation resolution, save state and UI. MES executes approved grid encounters and grid AI through supported spawn groups/API; AiEnabled supplies bot combat and crew. Space Engineers remains physical grid/identity authority. Stream distant NPC assets as persistent strategic records; materialize nearby assets with stable IDs, reconcile damage/ownership/loss, and never despawn player property. Unrelated vanilla/MES encounters are not automatically conquest assets. System/planetary maps consume the same authoritative campaign state. No new gameplay code until the rules are agreed, content catalog and dependency contracts validated, and existing-save migration designed.

References: https://github.com/MeridiusIX/Modular-Encounters-Systems/blob/master/Data/Scripts/ModularEncountersSystems/API/MESApi.cs ; https://steamcommunity.com/sharedfiles/filedetails/?id=2841278915
