# MES: Conquest — Core ruleset v0.1 (proposed)
Design draft for review; not an approved runtime specification. Inspired by Total War: Shogun 2.

## Campaign
Each eligible faction starts with a small frontier, a basic HQ and starting treasury; most land is unclaimed. No fixed eight-region partition. One strategic round per 60 minutes of active simulation by default (configurable; no offline catch-up initially). Each faction may make one major strategic decision per round: expand, construct, upgrade, produce, trade, negotiate, declare war, attack, defend or save. Decisions depend on treasury, infrastructure, threats, neighbours and faction personality. No omniscient free reinforcements.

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

## Frontiers and progression
Use a connected spherical cell graph with mutable ownership; frontiers are edges between different owners. Expand only into adjacent unclaimed cells; conquer enemy cells only through successful operations during war. Installations anchor control; isolated holdings can be cut off. Growth upgrades from small outpost to fortified base, industrial centre and shipyard; production requires the relevant installation and time. Losses permanently remove assets. Factions can collapse when they lose their last viable territorial/strategic holding. Planetary victory is control of the planet or a defined negotiated victory; system campaign aggregates planetary and orbital holdings, not just EarthLike.

## Turn and execution
Round order: reconcile physical asset events, collect income/pay upkeep, complete queued projects, evaluate all factions against the same snapshot, reserve costs, resolve conflicting claims/operations deterministically, commit persistent state, materialize relevant changes. Nearby combat is resolved in-game; distant combat is simulated using committed forces. Never resolve a live encounter twice. Actual player actions enter the same campaign outcome ledger; player construction and native credit transactions need separate integration design, not double charging. Preserve captured grids and native ownership. No unlimited encounters from the campaign.

## Architecture
Conquest owns strategic clock, faction state, economy, territory graph, diplomacy, decision-making, production and operation resolution, save state and UI. MES executes approved grid encounters and grid AI through supported spawn groups/API; AiEnabled supplies bot combat and crew. Space Engineers remains physical grid/identity authority. Stream distant NPC assets as persistent strategic records; materialize nearby assets with stable IDs, reconcile damage/ownership/loss, and never despawn player property. Unrelated vanilla/MES encounters are not automatically conquest assets. System/planetary maps consume the same authoritative campaign state. No new gameplay code until the rules are agreed, content catalog and dependency contracts validated, and existing-save migration designed.

References: https://github.com/MeridiusIX/Modular-Encounters-Systems/blob/master/Data/Scripts/ModularEncountersSystems/API/MESApi.cs ; https://steamcommunity.com/sharedfiles/filedetails/?id=2841278915
