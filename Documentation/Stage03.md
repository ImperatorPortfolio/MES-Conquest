# Stage 03 — HQ capture

## Ownership and migration
One dedicated RemoteControl/CQ_LargeControlCore, using the existing AI model and construction stages, normal components and no Dark Matter admin power or key. Imported battery definitions are retained; stray XML terminator removed. A fresh remote object builder uses the existing remote's cell, orientation, colour and NPC ownership. Old waypoint, toolbar and drone AI state is not copied; autopilot is disabled. The core is visible in the build menu to permit rebuilding at the registered objective cell. Only registered static HQs are eligible. Multiple/no remotes, non-NPC ownership, or a cell whose removal would split the grid are rejected and logged. If placement fails and the cell is empty, the original remote is restored. The registered cell survives snapshot ID remapping; it is not regenerated after damage or destruction. Existing saved campaign fields remain additive.

## Capture
Native grinder ownership-line and welder repair; full integrity, actual local player's identity on registered core, hostile territory, player within 50 m. Save capture intent before ChangeGridOwnership; verify majority and minority owner lists on later update before recording victory. Only one physical grid transfers. No cross-grid ownership, global faction defeat or unrelated encounter suppression. Original NPC assignment retained for strategic history; effective owner drives UI and border colours. Player without a faction is supported. Captured or pending HQ never streams. Orange objective GPS within 500 m, removed on departure/capture, no custom HUD dependency. GPS is a location marker, not a model outline. Existing personal markers are not deliberately modified.

## Runtime acceptance (not executed)
1. Back up world; reload and approach an existing and a fresh HQ. Confirm exactly one visible AI core replacing remote in same cell; no admin battery.
2. Within 500 m, objective GPS appears. Leave range: marker removed. Return: marker restored.
3. Grind below ownership line, weld fully. Damage alone, unowned core or spectator alone must not award region.
4. Verify whole registered grid is player-owned and region/map/border changes. Save/reload and travel beyond ViewDistance; captured HQ remains, no enemy duplicate.
5. Check native PCU/ownership limits, core installation failures, destroyed/rebuilt objective, pending recovery and factionless player. Review log. This is offline first-pass implementation, not verified in-game.
