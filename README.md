# MES: Conquest

A living system campaign. The game loads directly into the campaign; there is no faction setup screen or Start button. Use `/cq` for the map and `/cq help` for the current commands.

## Current campaign controls

| To do this | Use this |
|---|---|
| Find your sector or border | `/cq me`, `/cq sector`, `/cq walls`, `/cq border` |
| Build, upgrade, or recruit | `/cq build TYPE`, `/cq upgrade SITE-ID`, or click your facility's map marker and select a role |
| Inspect or cancel recruitment | `/cq recruit SITE-ID`; founders can use `/cq recruit cancel JOB-ID` to refund part of the unfinished work |
| Locate an operation | Click its map marker. Fixed-site GPS waits for verified placement; a non-live mobile marker is labelled as an estimate. |
| Improve goodwill or propose peace | `/cq diplomacy TAG` or `/cq ceasefire TAG status`; campaign armistice requires confirmed native peace |
| Establish an offworld foothold | A supplied ground HQ supports a powered launch complex. Choose a lander in its build queue, select a planet and sector, then commission, fly, land and establish a powered Core. |

The Barracks trains line patrols, garrisons, engineers and heavy infantry. Vehicle and drone factories, Special Operations Wings, shipyards and launch complexes each have their own roster and slots. Jobs use the faction treasury and pause when their site has no native power or loses supply.

The Kestrel lander carries the founding kit, the Jackal dropship carries an existing line squad, and the Atlas carries an existing docked grid. These are separate player-flown native prefabs; a voyage does not generate duplicate passengers or payload grids. `/cq voyage list` shows their state.

NPC factions choose funded expeditions dynamically. Their paid ships can be encountered in open space and ownership waits for real ground-outpost placement. Experimental native NPC takeoff is admin-only and off by default; autonomous orbit insertion and landing are not enabled. Existing saved installations keep their native snapshots. New ore surveys remain gated rather than claiming unverified deposits.

## Historical implementation notes

### Starter campaign (Stage 01)
Fresh offline Star System worlds use the new V2 starter campaign: up to 12 native territorial NPC factions, one provisional Level I native HQ per faction and a 5 km surface-radius claim after physical commissioning. Enable Economy in world settings; MES/AiEnabled are optional and not yet integrated. Ctrl+Shift+Q opens the single planetary conquest map, system scope and Controls. Faction roster is paged; select a holding or faction row for native identity, relation, HQ status, area and GPS. Unclaimed terrain has no political fill. Pending HQs are marked but grant no control. Faction registration and HQ commissioning continue as the world runs; new registrants may fill remaining slots. /cq diag (admin) logs the native roster and commissioning status. Existing V1 saves retain the original campaign and capture systems. For V2, economy, expansion, new fort polygons, capture and victory are not active yet. See Documentation/FrontierFoundation.md for the current design and acceptance. Game runtime validation remains required.

## Administrator simulation
Open Ctrl+Shift+Q > Admin simulation as a native administrator. Advance one forecast round, browse backward/forward through stored snapshots, inspect faction economics, frontier construction and the paged action log. Forecast starts from commissioned HQs and native diplomacy, but never changes the live world. See Documentation/AdminSimulation.md for rules and acceptance.

## Historical V1 instructions and development notes
# MES: Conquest — Stage 01
Content-independent territorial strategy for Space Engineers 1. This revision targets a single EarthLike planet in an offline world and requires a game build exposing Keen's native MyModScreen API.

## Repository layout
The Git working tree is the existing SpaceEngineers/Mods directory. Only the MES-Conquest/ child is the game-loadable mod. Other installed mods are excluded by .gitignore. Do not copy the repository root into another mod folder.

With the game closed, pull from main inside %APPDATA%/SpaceEngineers/Mods. In the world settings enable the local MES-Conquest mod, Experimental Mode and Offline mode. Enable Economy for native NPC factions. Start a fresh Star System EarthLike game for initial acceptance. No imported assets, third-party prefab packs, MES or AiEnabled dependency is required for this stage. MES and AiEnabled can be installed but are not yet integrated.

## Controls
- Ctrl+Shift+Q or /cq: open native political map.
- Controls tab: toggle world-space borders, mark current/all HQs, clear HQ waypoints, mark nearest border.
- Administrators see a separate section with live diagnostics, log export and safe missing-HQ resurvey. /cq diag and /cq resurvey require native administrator permission.
- /cq walls: optional chat equivalent.
- /cq border: create or update a persistent HUD-visible GPS waypoint named CQ Nearest border at the nearest mathematical border. Chat and log report the distance. This is a test navigation command, not an HQ reveal.
- /cq hq: optional chat equivalent for the current territory HQ GPS.
- /cq hq 04: show a specified region's HQ (01-08); works from outside Earth too if the campaign is ready.
- /cq hqs: create/update GPS markers for every surveyed HQ; report pending surveys, unassigned regions and protected recovery blockers.
- /cq resurvey: resume missing-site surveys without resetting progress, ownership or existing HQ positions.
- /cq hq clear: remove only Conquest-owned HQ survey GPS markers, leaving border and personal GPS entries intact.
- !cq is an alternate prefix.

HQ markers are developer survey navigation, including hostile HQs. Each region has one marker, updated on repeated requests, colored according to current faction relation at the time of the request. Missing plans are reported; no coordinates are invented. The planetary conquest map displays surveyed HQ positions, and installations are proximity-streamed.

## Scope
Eight spherical Voronoi regions; real registered factions; persistent assignment; one planned HQ per assigned region, with continuous background search until a suitable site is found; one strategic HQ designation per hostile faction with a valid plan. Existing faction diplomacy is read, never changed. Missing faction roles and unsuitable HQ sites are reported, not invented. The planetary conquest map combines actual terrain geography with political ownership, surveyed HQ coordinates and player location. Walls are nonphysical 150 m transparent quads sampled along actual planet surface directions and streamed around the camera. The political layer does not control vanilla or MES encounters yet. HQs now stream native station prefabs on approach; see Stage02.md. See Documentation/Stage01.md.

## Verification
Mathematical independent reference checks passed; see Stage01.md. No game compiler or runtime available in the authoring environment. In-game compilation, UI, material appearance, faction pool, HQ suitability and performance are unverified. Report the full SpaceEngineers.log if the startup notification is absent.

## Border visibility update
Borders use saturated red (hostile), green (friendly), cyan (neutral), blue (player), and grey (unassigned/missing). Bright base, navigation and crest bands distinguish the translucent curtain. A camera-projected, distance-limited nameplate identifies the faction tag/name, diplomatic status, Earth region and distance at a nearby visible-in-frame border. It is a HUD annotation anchored to the world, not a physical sign or faction logo. It can be occluded by open menus but is not terrain-depth-tested. Toggle walls to hide both. Existing campaign data is unchanged.

## HQ streaming correction
The active free-spectator camera (or player in normal control) drives both load and unload using the same native offline world ViewDistance (Advanced World Settings). Run /cq diag to see the distance in metres. No separate HQ distance settings. Eligible stations save their native grid state before unloading and restore that saved state on return; ordinary inventory use no longer pins stations permanently. Physical player proximity, nearby characters/grids, linked grids and ownership still protect stations. See /cq hqs log output for retention reasons. Back up the world before validating snapshot restoration.

## Stage 03 — Territory capture
A dedicated Conquest Control Core uses the imported AI model with ordinary repair components, not the admin battery. Registered static HQs migrate their one replaceable NPC remote control to the core in the same cell. Within 500 m of a hostile core, an orange native GPS identifies it, including through walls. Grind below the ownership line and reweld to full integrity with your engineer owning the block. The registered HQ grid transfers to your identity; the territory changes control only after ownership verification. Captured HQs are persistent property, never streamed or enemy-restored. Solo and faction members supported. Destroying the objective is not victory; rebuild the exact registered cell. Existing assigned NPC territories without a site are automatically resurveyed on reload; existing captures and HQ locations are retained. Native encounter suppression and other grids are not changed. See Documentation/Stage03.md.

Core placement revision: prefer a safely replaceable native remote; otherwise a standard large-grid battery with normal battery power preserved. Objective GPS follows the active observer (including free spectator), but capture requires the actual engineer. Old failed installations retry once; see /cq diag for core counts and log for specific failures.

Core placement revision 3: the vanilla Military Watchtower uses three Warfare 2 batteries and no remotes. Both standard and Warfare 2 large batteries are now supported; rejected candidates log the exact reason. Older installation failures retry once without resetting the campaign.

Core catalogue revision 4: native-family priority and verified footprint checks; new programmable/timer/relay/sensor variants, existing remote and battery variants, conservative same-grid vacant-cell fallback. AI and event-controller replacement variants require exact native component definitions and are not enabled yet; antennas/beacons remain excluded. Captured HQ survey GPS automatically refreshes to the controlling faction and political colour, including existing captures, without recreating cleared markers.

## HQ survey recovery
Existing campaigns with missing assigned HQs resume a bounded, round-robin background survey automatically. After the local search, a progressive equal-area sphere sequence samples the whole territory, without a finite rejection cutoff. The survey uses the exact selected native prefab footprint and spawn slope threshold. Existing planned/captured HQ locations and lifecycle state are never replaced. Newly found sites are saved before proximity spawning, and each eligible site resumes from its saved attempt counter. Missing factions/prefabs and survey errors are logged and deferred, not silently marked complete. Unassigned regions have no HQ until assigned; no faction is invented. If terrain never meets the native prefab constraints, the survey stays pending; this is not a guarantee of placement on arbitrary terrain. Existing blocked or previously spawned HQs are not blindly relocated. Reload the existing save with the update, unpause, watch the site-ready messages, then /cq hqs. See Documentation/Stage02.md for acceptance.

## Campaign completion and geographical map
Military victory is persisted when every hostile territorial objective is captured and no hostile or missing faction territory remains. Unassigned regions do not block victory. Existing captured campaigns are evaluated on reload. /cq victory shows progress or reopens the completion screen. The political map now samples actual EarthLike radial elevation and surface voxel material into a session-owned generated 512x256 geographical texture, with translucent political colors. See Documentation/CampaignVictoryAndGeography.md for migration policy, limitations and acceptance.

## Strategic conquest workspace — Stage 03
Ctrl+Shift+Q or /cq map opens a tabbed native command workspace. Planetary: select a territory by clicking the map or sidebar, view geography, territory ownership, borders and surveyed HQs together on one conquest map, wheel zoom (1x–8x), right-drag pan, reset/recentre, inspect ownership, HQ status and spherical area, set an existing HQ GPS, and review victory. System: browse actual world planets/moons by entity, select chart symbols or list entries, and return to the active EarthLike campaign. Other bodies are informational; no fake system ownership or orbit simulation. Political overlay is a capability-adaptive cached premultiplied texture (up to 2048x1024), with an immediate native-sprite baseline if unavailable or updating; geography progressively refines from 512x256 to 2048x1024. See Documentation/StrategicWorkspace.md.

The strategic workspace and victory screen use Warfare 3's standard native background panel and close button. Navigation is flat, the intelligence sidebar can be hidden for a larger atlas, and map/system markers use validated native sprite glyphs. All Stage 03 controls remain available.
