# Sprint — Phase 3M: Maps & Terrain

> **Purpose:** Implementation guide for Phase 3M (slices 3M.1, 3M.2, 3M.5, 3M.3, 3M.4). Hand this to Claude Code alongside `CLAUDE.md`. Unlike the 3B sprint docs, this one covers a whole **phase**: the five slices share one map model, one pathfinder and one line-of-sight function, and each slice extends what the one before it built. It also opens with a small movement fix that doesn't need any map work (PR 0: allies pass through each other, and nobody ever ends up sharing a cell). The decisions are below (B1–B5 for that fix, M1–M24 for the maps). Settle the ones marked **to confirm** before the PR that needs them, then treat them as locked and note any change made during implementation here, as `SPRINT_3B3.md`, `SPRINT_3B4.md` and `SPRINT_3B6.md` did. For the high-level plan see `ROADMAP_STRATEGIC.md` (Phase 3M). Elevation details come from `ELEVATION.md` (locked by M21), ley points from the design spike `LEY_LINES.md` (locked 2026-12-05).
>
> **Status:** ✅ Complete. PR 0 (allies pass, no stacking) done 2026-12-05; PR 1 (large maps & camera) done 2026-12-05; PR 2 (map files, walls & pathfinding) done 2026-12-05; PR 3 (line of sight) done 2026-12-05; PR 4 (ley points) done 2026-12-05; PR 5 (terrain types) done 2026-12-05; PR 6 (elevation) done 2026-12-05. All decisions except M15–M19 were locked on 2026-11-26 (✅ marks the ones chosen explicitly; everything else was accepted as written). M15–M19 were rewritten from the ley points design spike and locked on 2026-12-05, including the six implementation details (a)–(f) (all as recommended). Every decision in this doc is now locked.
>
> **Goal:** The battlefield becomes part of the tactics. Maps can be bigger than the screen, with pan, zoom and a camera that follows playback. Maps are hand-written text grids with **walls** that block movement and sight, so movement becomes real **pathfinding** and ranged attacks need **line of sight**. Maps carry **ley points**: cells where ley energy surfaces, which strengthen whoever stands on them in the way their **ley affinities** say. Floor cells have **terrain types** that cost more to cross or block sight. Cells have a **height**: slopes cost more to climb, cliffs can't be crossed, and high ground gives an edge in a fight. The enemy AI copes with all of it at a basic level. Each piece can be tried in a new Quick Battle on its own map.

---

## Requirements

| # | Requirement | Where | Slice | PR |
|---|---|---|---|---|
| G1 | Maps of any size up to a cap, chosen per encounter | M1 | 3M.1 | 1 |
| G2 | Camera: pan, zoom, center on selected, follow playback; stays smooth on the largest map | M2, M3, M4 | 3M.1 | 1 |
| G3 | Map files: a text-grid terrain layer, referenced by battle presets, picked by the GM | M5, M6, M7 | 3M.2 | 2 |
| G4 | Walls occupy whole cells and block movement | M5 | 3M.2 | 2 |
| G5 | Pathfinding replaces straight-line movement everywhere (resolver, validator, AI, client), with no corner cutting and deterministic ties, and the client and server agree on every path | M8–M12 | 3M.2 | 2 |
| G6 | Line of sight: a pure Rules function; ranged attacks and abilities need it | M13, M14 | 3M.2 | 3 |
| G7 | Ley points (shapes, power, aspects, overlaps); ley affinities on profiles; Channeling as a derived condition; `channeled` abilities | M15–M19 | 3M.5 | 4 |
| G8 | Terrain types with movement costs and blocks-movement / blocks-sight flags | M20 | 3M.3 | 5 |
| G9 | Height levels, slopes, cliffs, high-ground combat bonuses, sight over terrain | M21, M22 | 3M.4 | 6 |
| G10 | Enemy AI: path around walls, avoid costly terrain where a cheaper route exists, prefer ley points and high ground on ties, obey line of sight and the melee height rule | M23 | all | 2–6 |
| G11 | Rules scenarios with map layers, so map rules can be tested without the server | M24 | all | 2–6 |
| G12 | Allies pass through each other's cells; enemies block, with no head-on swaps | B1, B2 | — | 0 |
| G13 | No two combatants ever share a cell after a step or at the end of a move (fixes the stacking bug) | B3, B4 | — | 0 |

**Not in scope** (roadmap): walls between cells, doors, destructible walls, hazard cells and anything that changes the map mid-fight (3D.4); volatile and changing ley points, ley lines (linked ley points) and ley points that harm (3D.4); a visual map editor; a minimap (add in PR 1 only if cheap); multi-storey buildings, flying, falling and knockback (`ELEVATION.md` §11). See **Not in this phase**.

---

## Decisions

All decisions except M15–M19 are locked (2026-11-26). ✅ **Decided** marks the ones chosen explicitly; the rest were accepted as written. M15–M19 come from the locked ley points spike and were locked on 2026-12-05, with (a)–(f) decided as recommended.

### Movement blocking (PR 0, before 3M.1)

Today the lockstep movement loop (`RoundResolver.ResolveMovementPhase`) never looks at teams. A step is blocked by **anyone** standing in the next cell (ally, enemy, or a body), unless that occupant is itself moving and not blocked in the same step (quirk 2), which also lets two enemies walk through each other head-on. Two movers claiming the same cell are settled by Speed. And the "is the occupant still moving?" check depends on the order movers are looked at, which can stack two combatants on one cell (B3).

#### B1. Allies pass through each other; enemies block ✅ Decided

- A mover may **step into a cell held by an ally** (`Relations.Between` is `Ally`) whether that ally is standing still, moving, blocked or not acting this tick. It may not **stop** there (B2).
- ✅ A mover may **not** step into a cell held by an **enemy**, with one exception: the enemy is leaving that cell in the same step, to a cell other than the mover's (one combatant following another down a line). A **head-on swap between enemies is blocked** for both (quirk 2 no longer applies to enemies). Swaps between allies are fine.
- **Bodies** ✅ Decided (lands in PR 5, not here): any body (Downed, Stable or Dead; ally or enemy) can be **moved through**, but crossing its cell **costs extra movement**, and nobody can end a move on it (B2). The cost goes into the pathfinder's step cost with terrain (M20). Until PR 5, bodies keep blocking as they do today (quirk 9); the PR 2 pathfinder routes around them like any other obstacle.
- ✅ **Contested cells are unchanged and team-blind:** two movers can't *enter* the same cell in the same step; higher Speed takes it, a tie stops both. Passing through only applies to a cell an ally already holds. (This keeps every existing contested-cell scenario as it is.)
- Combatants with no team (scenarios without `side`) are everyone's enemy, so they block exactly as today.
- **Later:** a `passThroughEnemies` flag on `MoveEffect` (an ability like "Tumble") or a condition can lift the enemy rule. Not built here; B3's single occupancy check is where it would go.

#### B2. Nobody ends a move on someone else's cell ✅ Decided

This includes bodies: nobody ends a move on a Downed, Stable or Dead combatant's cell either.

A mover can be on an ally's cell mid-move, but its move can't **end** there, however it ends: it reached its target and an ally is now on it, it was blocked further on, it lost a contested cell, its budget ran out, or a reaction dropped it.

- At the end of the Movement phase, any mover sharing a cell with another combatant **backs up along the path it walked**, one cell at a time, and ends on the first cell it can keep. **Whoever got to a cell first keeps it**: a combatant's start cell counts as reached at step 0, so someone who didn't move this tick is never displaced. (Two movers can't reach a cell in the same step: that's a contested cell, B1.)
- Backing up can cascade: if a mover backs onto a cell another mover reached later, that one backs up in turn. Repeat until nobody shares a cell. It always ends, because the worst case puts everyone back on their start cells, which were all different at the start of the tick.
- A mover dropped mid-path by a reaction on an ally's cell is placed the same way (its body goes on the last free cell it passed).
- `MovementOutcome.Path` and `FinalPosition` report the walked path up to the cell it ended on, so playback and the feed match; the back-up isn't shown as extra steps. `StopReason` is `Blocked` (blocked by whoever holds the cell it couldn't stop on).
- **Planning:** the client already refuses a destination someone stands on. The server doesn't check it (positions change) and B2 handles it at resolution.

#### B3. The stacking bug: occupancy is decided for the whole step, not mover by mover

*The bug:* A wants B's cell, B wants C's cell, C stands still. If A is checked first, B is still "an active, unblocked mover", so A is let in; then B is blocked by C and stays. A and B end on one cell. If B is checked first, both are correctly blocked. The result depends on plan order.

*The fix:* each step is settled as a whole:

1. Every active mover proposes its next cell. Contested cells (two or more movers entering the same cell) are settled by Speed, as now.
2. Repeat until nothing changes: a mover is blocked if its next cell is held by an **enemy** who won't have left it after this step (stationary, not acting, or itself blocked this step), or by an enemy swapping head-on with it (B1). Each new block can block others behind it, so the loop runs to a fixed point; plan order no longer matters.
3. Allies never block in step 2 (they can be passed through), so an ally chain like A→B→C just moves or passes.
4. Apply the steps; then the reaction hook, as now.

The same check with `isAlly` and (later) `passThroughEnemies` lives in one helper, `CanEnter(round, mover, cell, stepPlan)`, used by the lockstep loop and by nothing else.

#### B4. One invariant, tested everywhere

After every movement step, no two combatants share a cell **unless they're allies and at least one of them is mid-move**; after the Movement phase, no two combatants share a cell at all. A debug assertion in `RoundResolver` (throws in tests), and a property test that resolves a few thousand random small states with random move plans (seeded) and checks it.

#### B5. Enemy AI and the client follow the rule

- `EnemyAi`: its "clear path" check (`PathIsClear` and the `blockers` set) stops treating allies as obstacles along a path; ally cells are still excluded as destinations. It still avoids other AI walkers' destinations.
- Client: the move highlight and path preview already ignore who stands along the way; the destination rule is unchanged. During playback two tokens can overlap for a beat while one passes through the other; offset the passer slightly so both stay visible.
- Opportunity attacks and movement triggers are unchanged: passing through an ally's cell is a step like any other.

### Large maps & camera (3M.1)

#### M1. Map size: up to 60×60, set per encounter ✅ Decided

- **Cap 60×60** (the roadmap's lean), minimum 5×5. Width and height are independent (a 40×24 field is fine). `RulesConfig.MaxGridSize = 60`.
- Battle presets already have an optional `"grid": [w, h]` (default 20×20, validated by `BattlePresetCatalog`); PR 1 enforces the cap there. From PR 2, a preset that names a `map` takes its size from the map file and may not also set `grid`.
- GM encounters stay 20×20 until they can pick a map (M7).
- `EncounterService` already places players on row 0 and monsters on the last row by `gridHeight`; nothing else on the server assumes 20. The client does in places (`MapState` default, `grid.component.ts` fields, the `/preview` mocks): grep for `20` in `state/map/`, `features/encounter/` and `testing/` and make every reader use `MapState`.

#### M2. Rendering: three layers in one transformed viewport ✅ Decided

The grid today is a CSS grid of DOM cells (`*ngFor` over `cells$`), each with ~8 class bindings that call methods (`isInRange`, `isThreatened`, …) on every change detection. That's 400 cells; at 60×60 it's 3,600, and those method calls are what would make it slow.

- **Viewport:** one container with `overflow: hidden`; inside it a **board** element moved by a single CSS `transform: translate(…) scale(…)`. Cells get a fixed size (e.g. 32 px at zoom 1) instead of `1fr`.
- **Background layer** (new): one `<canvas>` the size of the **viewport** (not the board), sitting under the transformed board, that redraws the visible part of the map whenever the camera moves (once per animation frame at most) and when the map changes; never for planning clicks or playback beats. Drawing a screenful of cells is well under a millisecond, and a viewport-sized canvas stays sharp at every zoom level. (A board-sized canvas scaled by the transform would blur when zoomed in, and drawn at full resolution it would be up to 7,680 px square at 2× zoom on a high-DPI screen: hundreds of MB.) From PR 2 it draws walls, from PR 4 ley points, from PR 5 terrain fills, from PR 6 height shading and edges. One drawing module, `map-render.ts` (pure functions that take a 2D context and the map), so each later PR adds a pass.
- **Pan and zoom** move the cell and token layers with the board's one `transform` (the GPU does that without re-laying anything out) and tell the canvas to redraw with the same camera, so the three layers stay aligned.
- **Cell layer:** the DOM cells stay (E2E clicks `.cell[data-x][data-y]`, and hit-testing stays the browser's job), but transparent, with **precomputed class sets**: one `computed()` builds `Record<cellKey, string>` (or a few `Set<number>`s: in range, ability range, threatened, charge path, …) when the inputs change, and each cell binds a single `[class]`. No method calls per cell per change detection. `track` by cell key. The component goes `OnPush` if it isn't already.
- **Token layer:** unchanged (`.token-layer`, one element per combatant, auras, floating text), inside the same transformed board, so it pans and zooms with the map.

*Rejected alternative:* drawing cells and tokens on canvas / WebGL. Only worth it beyond the cap (roadmap: "only if maps beyond the cap are ever needed"), and it would mean re-doing hit-testing, tooltips and every E2E selector.

Canvas rather than a pre-rendered SVG: SVG with 3,600 rects is another DOM tree to transform.

#### M3. Camera controls ✅ Decided

- **Pan:** drag with the primary button on the board, with a 5 px threshold so a click still plans an action (a press that moves less than 5 px is a click); also middle-button drag, arrow keys / WASD, and edge buttons. Panning is clamped so the map can't be dragged fully off screen.
- **Zoom:** wheel (zooms around the pointer), **+ / −** buttons, range 0.4×–2×. **Fit** button (whole map in view).
- **Center on selected** (button and the `C` key): centers on the character you're planning for. Selecting a character from the tracker also centers on it if its token is off screen.
- **Start of an encounter:** fit the map if that keeps cells at least ~20 px; otherwise center on the party (the average position of your combatants) at zoom 1. A 20×20 map fits on a normal screen, so the existing E2E tests see the whole map with no camera input.
- Camera state is **view state**: signals in the viewport component, not NGXS. It survives round changes, resets on `EncounterStarted`.

#### M4. Camera during playback ✅ Decided

- **Follow** is on by default: before each beat, if any combatant the beat involves (movers, attackers and targets, reactors) is outside the inner 80% of the viewport, the camera eases (≈250 ms) to bring them in, keeping the zoom. If they're all in view, it doesn't move (no jitter on small maps).
- `ResolutionPlaybackService` exposes the cells the current beat involves (`focusCells` signal); the viewport reacts to it. `playback-timeline.ts` fills it per beat from data it already has.
- If the user pans or zooms during playback, follow pauses until the next round. A 🎥 toggle in the viewport corner turns follow off for good (kept in `localStorage`).

### Map format, walls & pathfinding (3M.2)

#### M5. Map files: a text grid

`server/src/RpgGame.Api/Maps/*.json` (copied to the output folder like presets), loaded and validated at startup by a **`MapCatalog`** (Singleton; stops the API naming the broken file, like `BattlePresetCatalog`).

```jsonc
{
  "id": "farmstead",
  "name": "Farmstead",
  "description": "A walled farmhouse with two doorways and a barn.",
  "terrain": [
    "........................",
    "..######.......#####....",
    "..#....#.......#...#....",
    "..#.............#..#....",   // doorway on the east side of the house
    "..######.......##.##....",
    "........................"
  ],
  // optional: where GM encounters place combatants (M7); presets give their own cells
  "spawns": { "party": [[1, 0], [2, 0], [3, 0]], "enemy": [[20, 5], [21, 5], [22, 5]] }
}
```

- `terrain`: one string per row, all the same length; the size of the map is the size of the grid (≤ the M1 cap). In PR 2 the only characters are `.` (floor) and `#` (wall); PR 5 adds terrain types (M20). Unknown characters fail validation with the row and column.
- **Walls occupy whole cells** (decided, roadmap): a wall cell blocks movement and line of sight. **Buildings** are walls arranged on the map; **doorways** are floor gaps.
- Validation: rows non-empty and equal length, known characters, size within the cap, `spawns` cells on floor and distinct. A preset that uses the map: every combatant's `at` must be a floor cell (and, as a warning in the test suite rather than a startup failure, reachable from at least one enemy).
- The map file format is also the scenario format (M24), so maps double as test fixtures.

#### M6. Storage: snapshot the map into the encounter

- **Rules:** a new immutable **`BattleMap`** (`Map.cs`): `Width`, `Height`, the terrain grid, and `IsWall(p)` / `InBounds(p)` / (from PR 5) `TerrainAt(p)` / (from PR 6) `HeightAt(p)`; `BattleMap.Open(w, h)` for a blank map. `EncounterState` gains `BattleMap Map`; `GridWidth` / `GridHeight` stay as properties forwarding to it, so most call sites don't change. The resolver and the AI never read a file.
- **Redis:** `encounter:map:{encounterId}` gains `mapId` (null for a blank map) and `terrain` (the row strings), copied from the map file when the encounter starts. Retuning a map file never changes a running encounter (same idea as profile snapshots). The roadmap's 3M.2 Redis contract.
- **Postgres:** `Encounter.MapId` (nullable string), migration **`AddEncounterMap`** (a real column this time, not snapshot-only). It records which map was used; the map itself lives in Redis for the encounter's lifetime.
- **Wire:** `MapDto` gains every map field of the phase now, so `EncounterStarted` changes once (as 3B.3 / 3B.6 did): `MapId?`, `MapName?`, `Terrain` (rows), `TerrainTypes` (PR 2: floor and wall; filled out in PR 5), `Heights?` (PR 6), `LeyPoints[]` and `Aspects` (PR 4). Empty or null until their PR.

#### M7. Where maps come from ✅ Decided

- **Battle presets** name one: `"map": "farmstead"` (`BattlePresetCatalog` checks it exists and the combatants' cells are floor). Presets without `map` keep `grid` and get a blank map.
- **GM encounters:** the GM picks a map in `GmFlowComponent` before **Start Encounter** (the roadmap's lean: pick from map files, blank stays the default). New `GET /api/maps` (id, name, description, width, height; `MapDto`-free summary) feeds the dropdown. `StartEncounter(joinCode, mapId?)` gains the optional argument (null → blank 20×20). Combatants go on the map's `spawns` in order (players on `party`, monsters on `enemy`); if a side has more combatants than spawn cells, or the map has none, the rest go on the nearest free floor cells to the last spawn (or to the top / bottom row as today), in a fixed scan order.

#### M8. Pathfinding: 8 directions, shortest by cost, no corner cutting

- A shared Rules **`Pathfinder`**: `Path(map, from, to)` → the cells from `from` to `to` (origin included), or null if there's no path. Steps go to any of the 8 neighbors. In PR 2 every step costs 1; the pathfinder takes its cost from one function, **`StepCost(map, a, b)`**, which PR 5 (terrain costs) and PR 6 (slopes, cliffs) extend without touching the search.
- **No corner cutting:** a diagonal step is legal only if both orthogonal neighbors it passes between are passable (not a wall; from PR 5 not a blocks-movement terrain; from PR 6 not across a cliff, `ELEVATION.md` §4.1).
- **Paths account for combatants** ✅ Decided. The pathfinder takes where everyone stands as well as the map:
  - **Standing enemies** are obstacles: paths go around them (and can't cut a corner past one, like a wall).
  - **Allies** can be passed through (B1) at no extra cost, but are never a path's end (B2).
  - **Bodies** are obstacles until PR 5, then passable at an extra cost (B1).
- **Which positions** ✅ Decided: the server routes each move from where everyone stands **at the start of that move's tick**. The client's preview routes from where everyone stands at planning, with your own queued moves applied. For a move in tick 1 those are the same positions, so the preview is exactly the path walked; for later ticks the preview is a forecast and is labelled as one. Within a tick, nobody re-routes: an enemy who steps into the path during the tick's lockstep still stops the mover (B1–B3). *Rejected:* routing every tick from the planning positions (the preview is always exact, but paths ignore that enemies moved in earlier ticks); re-routing at every lockstep step (most realistic, hardest to predict and to preview).
- **When enemies wall off the target** ✅ Decided: the move goes to the reachable cell closest to the target (by distance, then by path cost, then the M9 order), so the mover still advances and stops in front of the blockade. Planning rejects only targets the **map** makes unreachable (walls, later terrain and cliffs), because the enemies may move. *Rejected:* walking the map-only path and being stopped by the first enemy on it; staying put.
- The shared fixtures (M12) include combatants (position, team, status), so client and server agree on combatant-aware paths too.
- **Search:** Dijkstra over at most 3,600 cells (a binary heap, or a bucket queue while costs are small integers). Cheap enough to run per move per tick and for the AI's candidate cells; no caching needed in PR 2. If the AI's candidate loop turns out hot, compute one distance field per target and read it.

#### M9. Ties break the way movement does today

**On an open map with nobody in the way, the pathfinder returns exactly the path `ComputeChebyshevPath` returns today** (diagonal while both axes differ, then straight), so most existing scenarios keep their paths.

**Existing tests may change** ✅ Decided: where a mover used to walk into a standing enemy and stop, it now goes around (M8). Update those scenarios, characterization cases and seeded E2E steps case by case, each with a comment on why the outcome moved, rather than bending the rules to keep them.

Rule: among the cheapest paths, at each step take the neighbor that is still on a cheapest path, preferring (1) the straight-line step `(sign(dx), sign(dy))` toward the target, then (2) the other neighbors in a fixed order: the two steps that keep one axis of (1), cardinal before diagonal, then the rest clockwise from north. Implemented by running Dijkstra **from the target** (a distance-to-target field) and walking from the start, choosing among neighbors with `dist(n) + cost(step) == dist(here)` by that preference. Write the rule in `TICK_RESOLUTION.md` Decision 6, replacing quirk 8.

#### M10. Movement budget and unreachable targets ✅ Decided

- A move's cost is the sum of its path's step costs (cells, until PR 5). `PlanValidator` adds them up across the queue (each move from where the previous one ends) against the effective `MovementRange`, as it does with Chebyshev distance today. The client's move highlight shows **cells reachable within the movement left** (by path), not cells within distance.
- A target cell with no path, or a wall, is rejected at planning: "Can't reach (x, y) from here." (exact text goes in `contracts/plan-validation-cases.json` first).
- At resolution, `LegalPrefix` cuts the path where the budget runs out, as now. A path that has become impossible can't happen in 3M (the map is static until 3D.4); the resolver still treats a null path as "stays put" rather than throwing.
- `MovementRange` keeps its name; its meaning changes from "cells per round" to "movement points per round" in PR 5 (one point per open step, so nothing changes until terrain costs exist).

#### M11. Everything that walks uses the pathfinder

| Today | From PR 2 |
|---|---|
| `RoundResolver.ComputeChebyshevPath` (plain moves, Disengage, ability moves) | `Pathfinder.Path` |
| `RoundResolver.DestinationNear` (Charge, the AI): the free cell within reach of the target, closest to the caster by Chebyshev distance | closest by **path cost** from the caster (unreachable cells skipped); same tie-breaks after that |
| `PlanValidator` move / Disengage / Dash / Charge estimates: Chebyshev distance | path cost |
| `EnemyAi` walk and charge paths, `ChooseMove` candidates ("closer to the target") | path cost and `Pathfinder.Path`; "nearest enemy" = nearest by path cost, ties as today |
| Client `plan-queue.ts`: `chebyshevPath`, `walkQueue`, `estimateMoveToTarget`, `abilityCellError`, `provokedBy`; the grid's move / Dash highlight | the TypeScript pathfinder (M12) |

Distance-based **ranges** (melee reach, ability ranges, Overwatch, auras) stay Chebyshev: a wall doesn't make a target further away, it hides it (M13).

#### M12. Client and server agree on paths: a TypeScript port with shared fixtures ✅ Decided (roadmap lean)

- `client/src/app/rules/pathfinder.ts` (pure, no Angular): the same search, step cost and tie-break as the C# one, line for line where possible.
- **`contracts/pathfinding-cases.json`**: map rows, from, to, expected path (or null), expected cost. Run by `PathfinderTests.SharedCase` (server) and `pathfinding-cases.spec.ts` (client), like `plan-validation-cases.json`. Cases cover open-map equivalence with the old Chebyshev path, corridors, doorways, corner cutting, unreachable targets and tie-breaks; PR 5 and PR 6 add cost and height cases. A new path rule: add rows here first.
- *Rejected alternative:* the server returns each planned move's path. That costs a round trip per hover and breaks the instant move preview.

### Line of sight (3M.2)

#### M13. Line of sight: symmetric, cell centre to cell centre, integer maths ✅ Decided

`LineOfSight.Clear(map, a, b)` in Rules (and its TypeScript twin, with shared fixtures `contracts/line-of-sight-cases.json`):

- The segment from the centre of `a` to the centre of `b` is blocked by any **blocking cell whose interior it passes through** (walls in PR 3; blocks-sight terrain in PR 5; higher terrain in PR 6). The two end cells never block.
- **Corners:** where the segment passes exactly through a grid corner, the two side cells that only touch the corner block only if **both** of them block. So you can see diagonally past one wall corner, not between two walls that meet at a corner.
- **Symmetric** by construction: if A sees B, B sees A. Simultaneous play gets confusing if a shot can only go one way (`ELEVATION.md` §6).
- **Combatants don't block sight** in v1 (no soft cover; cover is 3D.2).
- Computed with integers only (doubled coordinates, exact crossing tests), so client and server can't disagree on rounding. *Rejected alternative:* Bresenham — cheap, but not symmetric.

Note the deliberate difference from movement: moving diagonally past a single wall corner is not allowed (M8), but seeing or striking past one is.

#### M14. What needs line of sight ✅ Decided

**Everything that checks a range checks line of sight in the same place**, `RoundResolver.CheckAttackTarget` and its heal / condition twin (the single reach check `ABILITIES.md` A4 reserved for this):

- basic melee and ranged attacks, attack, heal and condition abilities, `auto` targets (Cleave finds only targets it can see), Stabilize;
- reactions: opportunity attacks, Brace and Overwatch (from the watcher to the mover's new cell), Intercept (to the ally);
- a moving ability (Charge) checks its target when the move starts, as range already does.

For melee, line of sight only ever matters in one case: two diagonal neighbours with walls on both of the other corner cells can't hit each other (or make opportunity attacks on each other).

- A target out of sight is wasted with a new reason, **`NoLineOfSight`** (wire `no_line_of_sight`; feed "… has no line of sight to Goblin"). Like range, it starts the cooldown.
- **Planning doesn't check it** (positions change during the round, exactly as with range). The client shows it: while an attack or ability is armed, targets out of sight from where the queued moves end are greyed with a "No line of sight from (x, y)" tooltip.
- The AI only plans ranged attacks and ranged abilities at targets it will see from where its walk ends.
- **3C.1** reuses `LineOfSight.Clear` for vision; whether vision also uses the same corner rule is settled there (lean: yes).

### Ley points (3M.5)

> **Locked from the design spike** `docs/design/LEY_LINES.md` (locked 2026-12-05), which has the reasons; M15–M19 turn it into implementation decisions. Ley points and resonance are one concept: a ley point is a set of cells with a power and an optional aspect, and each combatant's **ley affinities** decide what Channeling one does for it. Map-wide resonance, `resonanceScaling`, `resonanceBonus` and `leyBonus` are gone.
>
> **Decided 2026-12-05** (implementation details the spike didn't settle; all as recommended, ✅ in the text): **(a)** aspects as a code list or a data file (M15); **(b)** what `healingDone` and `cooldownReduction` cover (M17); **(c)** Ravager on opportunity attacks and Brace (M17); **(d)** how the Channeling bonus is reported (M18); **(e)** where `requiresChanneling` checks the position at planning (M18); **(f)** whether 3M.5 ships an ability that requires Channeling (M19). (b) is "fine for now": revisit if Mender or Adept feel off in play.

#### M15. Map data: ley points

Map files gain (`LEY_LINES.md` §4):

```jsonc
"leyPoints": [
  { "id": "heart",  "shape": "point", "at": [12, 9],  "power": 3 },
  { "id": "forge",  "shape": "area",  "at": [4, 15],  "radius": 1, "power": 2, "aspect": "flame" },
  { "id": "stream", "shape": "line",  "path": [[0, 6], [9, 6], [14, 11]], "power": 1, "aspect": "water" }
]
```

- Shapes `point`, `area` (Chebyshev `radius` 1–3), `line` (waypoints joined by straight Chebyshev segments: a diagonal is a staircase of cells; walls on the way are skipped) and `all` (every floor cell, used sparingly). `power` 1–3; `aspect` one of the twelve (§7.1 of the spike) or absent (raw).
- `MapCatalog` validates: unique ids, power, a known aspect, `radius` for areas, at least two waypoints for lines, cells on the map, at least one floor cell per ley point. Ley points **may overlap** (the old "areas don't overlap" rule is gone).
- **Compiled per cell** (`LEY_LINES.md` §3.1): the cell's `power` is the highest of any ley point there; its `aspects` are each aspect there with its power. Same aspect or raw + raw: the stronger wins (ties: first listed). Opposed aspects (life ↔ death, holy ↔ unholy, order ↔ chaos, flame ↔ water, wood ↔ metal, stone ↔ wind): the stronger wins and the other isn't there. Different, non-opposed aspects: both stay. Rules: `BattleMap.LeyPoints` (`LeyPoint(Id, Power, Aspect?, Cells)`, cells expanded at load) and `BattleMap.LeyAt(p)` → `LeyCell(Power, Aspects)` or null, built once per `BattleMap`. The client mirrors it in `rules/ley-field.ts`, pinned by a shared fixture `contracts/ley-field-cases.json` (each shape, staircase lines, walls skipped, the three overlap cases) like the pathfinding and sight fixtures.
- Copied into `encounter:map:{encounterId}` as `leyPoints` (the list, shapes as authored) and sent on `MapDto.LeyPoints` (M6; there is no `Resonance` field). The list is the source of truth everywhere, so 3D.4 only ever changes it.
- ✅ **Decided (a): aspects as code or data.** A fixed list in Rules (`RulesConfig.Aspects`: the twelve names and the opposed pairs), sent once on `MapDto.Aspects` so the client compiles overlaps from the server's table, for the same reasons as M20's terrain list. It becomes a catalog file in 3D.4, when aspects gain effects of their own (`LEY_LINES.md` §10.2). `AbilityCatalog`'s tag list reads the same twelve (`shadow` removed; no ability uses it).
- Ley points are public and visible through fog (3C.1).

#### M16. Channeling: a derived condition, worked out from where you stand

- A standing combatant on a ley cell is **Channeling** it. Downed, Stable and Dead combatants don't Channel. Any number can Channel the same cell.
- **When** (`LEY_LINES.md` §6): attacks, heals and their hit and damage modifiers use where the actor and the target stand after the tick's Movement phase (at the step, for reactions resolved during movement); cooldown reduction uses where the user stands when the ability's tick is reached; movement and AP budgets use where the combatant stands at the start of the round, like conditions' budget changes (`ConditionMath.EffectiveMovementRange` / `EffectiveMaxAp`, sent as the effective `movementRange` / `maxAp` with the reason). Recomputed after every tick's Movement phase and at each movement step (`RoundContext.Channeling`).
- **What:** a derived `ActiveCondition` (id `channeling`, beneficial, named after the affinities, e.g. "Channeling: Ravager, Marksman") whose modifiers are the combatant's affinities × power (M17). It's added to the conditions `ConditionMath` reads, so hit, dodge, damage dealt and taken and budgets need no new path. It's **never stored** in the conditions hash, never refreshed, resisted, expired or cleared by falling (it just stops when you're not standing on a ley cell), and doesn't count for "a buff its target doesn't have yet" in the AI.
- **Power for an action** (aspects, `LEY_LINES.md` §7): the cell's `power`, or for an ability that shares an aspect present in the cell, the higher of that and the aspect's power + 1 (max 4). Defensive modifiers (Dodge, damage taken) and budgets have no ability, so they use the cell's `power`. So the offensive half of the condition is worked out **per action**, not once per tick.
- **Planning preview:** the client works it out for where the queued moves end and shows it on the action bar and ability tooltips, for your own combatants and enemies (`LEY_LINES.md` L17).

#### M17. Ley affinities

- **Catalog:** `server/src/RpgGame.Api/Ley/affinities.json` + `AffinityCatalog` (stops the API naming the broken affinity), loaded before `CombatProfileCatalog`. An affinity is `id`, `name`, `description` and `perPower`: the condition modifier vocabulary (`accuracy`, `dodge`, `attackKind`, `damageDealt`, `damageTaken`, `movement`, `ap`, `periodic`) plus two new modifiers, `cooldownReduction` and `healingDone`. Rules: `AffinityDefinition`.
- **Starting six** (all +1 per power, tuned later): Ravager (melee damage), Marksman (ranged accuracy), Adept (cooldown reduction), Mender (healing done), Warden (Dodge), Strider (movement).
- **Profiles:** `leyAffinities` (list of ids, default none) in `profiles.json` and as a battle-preset override; the same id twice is rejected. Snapshot on `EncounterCombatant.Profile` (`CombatProfileValues.LeyAffinities`, full copies like abilities; null = none), migration **`AddLeyPoints`** (model snapshot only, shared with M18). Rules: `CombatProfile.Affinities`. Shipped: Bruiser and Brute Ravager, Scout Marksman, Skirmisher Mender, Grunt none. No existing preset has ley points, so nothing changes in them.
- **Several affinities:** each is multiplied by the power and the results are added (two affinities changing the same thing add up). Total cooldown reduction is capped at `RulesConfig.MaxLeyCooldownReduction` = 2; a cooldown never goes below 1.
- ✅ **Decided (b): what the two new modifiers cover.** `healingDone` adds to each `HealEffect` of an ability (Mend), once per heal, not to periodic healing (Regenerating) or Stabilize. `cooldownReduction` applies to any ability with a cooldown whose tick is reached while Channeling, prepared reactions included (their cooldown starts then too); `AbilityUse.CooldownReduction` carries it to the end-of-round cooldown step.
- ✅ **Decided (c): Ravager on reactions.** Yes. "Melee damage" applies to every melee attack the Ravager makes, opportunity attacks and Brace included, at the step they fire. It makes a Ravager on a ley point dangerous to walk past, which suits a brawler holding ground.

#### M18. Aspects and `channeled` abilities

- **`channeled`** (optional on an ability): `{ "minPower": n, "aspect"?: "flame", "effects": [ … ] }`. When the ability resolves and its user is Channeling with a power for that action (M16) of at least `minPower`, and the cell has that aspect if one is given, its `effects` resolve too, as the ability's own do (an `apply_condition` in the Effects phase, `requiresHit` as written). Rules: `AbilityDefinition.Channeled`.
- **`requiresChanneling`** (flag): the ability only does anything while Channeling; its main effects go in the `channeled` block (`AbilityCatalog` rejects the flag without one). At resolution, not Channeling → wasted (`WastedReason.NotChanneling`, wire `not_channeling`, feed "… isn't on a ley point"), cooldown still starts. At planning `PlanValidator` rejects it unless its user would be on a ley cell: new shared rows in `contracts/plan-validation-cases.json`, message "{Ability} needs its user on a ley point".
- ✅ **Decided (e): which cell planning checks.** Where the moves queued **before** the ability end (moves after it don't matter; it resolves in its own tick, after that tick's movement). The spike said "the queue ends on a ley cell"; this is the precise version.
- **`resonanceScaling` is removed** from `AbilityCatalog` and `abilities.json` (it was never stored). `channeled` condition copies are snapshotted like `apply_condition`'s, in the same `AddLeyPoints` migration.
- ✅ **Decided (d): how the bonus is reported.** Compute it through `ConditionMath` (M16) but report Channeling's share in its own fields, following M22: `AttackRoll.ChannelingAccuracy` / `ChannelingDodge`, `AttackOutcome.ChannelingDamage`, `HealOutcome.ChannelingHealing`, the cooldown cut on `AbilityUse`. The feed adds "(+3 channeling)" and the timeline "(+3 Channeling)" only when non-zero, and the existing "(+n from conditions)" text excludes it, so existing strings stay byte-for-byte.
- Feed lines don't name Channeling every tick (it would be noise); the suffixes say it.

#### M19. Content for 3M.5

- `firebolt`: `resonanceScaling` → `"channeled": { "minPower": 3, "aspect": "flame", "effects": [ { "kind": "apply_condition", "condition": "burning", "duration": 2, "requiresHit": true } ] }` (it already sets Burning for 1; on strong flame energy the burn lasts longer). A flame 2 ley point counts as 3 for it.
- `mend`: `"tags"` gains `life`; `"channeled": { "minPower": 3, "aspect": "life", "effects": [ { "kind": "apply_condition", "condition": "regenerating", "duration": 1 } ] }`.
- ✅ **Decided (f): a `requiresChanneling` ability.** Ship one so the flag is used in play, **Ley Burst** (2 AP, cooldown 3, `auto`, every enemy within 1, d6 + 2, tags `spell`; `requiresChanneling`, `minPower: 1`), given in the Quick Battle only.
- A **Wellspring** map (24×18): `heart`, a raw power-3 point in the middle; `forge`, a flame power-2 area near the enemy side; `grove`, a life power-2 area near the party side that a water power-1 `stream` line runs through (the non-opposed overlap); a short death line crossing the grove's edge (the opposed overlap). A **Ley Points** Quick Battle on it: Bruiser (Ravager), Scout (Marksman, Firebolt) and Skirmisher (Mender + Strider, to show two affinities; Mend, Ley Burst) against a goblin Shaman (Grunt with Adept and Mend), a goblin Firestarter (Grunt with Adept and Firebolt), a Brute (Ravager) and Grunts (none). Warden is given to someone in a scenario rather than the preset.

### Terrain types (3M.3)

#### M20. A fixed terrain list in Rules, sent to the client ✅ Decided

- **`RulesConfig.Terrain`**: a small fixed list in code, not a catalog file or table (the roadmap allows either; the client needs the same costs and flags, and a code list can't drift from a snapshot). It's sent once on `MapDto.TerrainTypes` so the client renders and paths from the server's numbers.

| Code | Name | Move cost | Blocks movement | Blocks sight |
|---|---|---|---|---|
| `.` | Floor | 1 | — | — |
| `#` | Wall | — | yes | yes |
| `,` | Rough ground (rubble, brush) | 2 | — | — |
| `~` | Shallow water | 2 | — | — |
| `T` | Thicket | 2 | — | yes |
| `=` | Deep water | — | yes | — |
| `x` | Chasm | — | yes | — |

  Thicket is the one that hides without walling off; it's what 3C.3 ambushes need. Chasm and deep water block movement but not sight (the roadmap's examples). The numbers are the roadmap's tuning defaults.
- **Step cost = the cost of the cell you step into**, the same for diagonal and cardinal steps. Blocks-movement cells can't be entered and can't be cut past diagonally (M8). Blocks-sight cells block line of sight like walls (M13).
- **Budget:** `MovementRange` is now movement points. A step that costs more than the points left isn't taken (the move stops short). `PlanValidator`: "(x, y) costs 6 movement; you have 4 left." Charge's and Dash's `maxCells` become movement points too (name unchanged in the data; documented in `abilities.json`'s header). Charge's `BonusIfMoved(MinCells)` keeps counting **cells** moved, not points.
- Client: a fill or pattern per terrain type on the background canvas, a legend, the terrain name and cost in the cell tooltip; the move highlight shows reachable cells by cost (M10).
- **Bodies** (B1): from this PR a cell with a body (Downed, Stable or Dead, any side) is passable at **+1 movement** on top of its terrain (✅ decided; `RulesConfig.BodyMoveCost`) and can't be the end of a move. A combatant counts as a body only once Downed, Stable or Dead. Not a terrain type (bodies aren't in the map file): the step cost reads them from the combatants, which the pathfinder already takes (M8). Bodies don't block sight.
- No damage, no conditions, no ley energy from terrain (3D.4).

### Elevation (3M.4)

#### M21. Lock `ELEVATION.md` §12 as recommended ✅ Decided

All twelve recommendations are locked:

| # | Decision | Recommendation |
|---|---|---|
| 1 | Height model | Integer level per cell, 0–9 (`heights` rows of digits, optional, missing = all 0) |
| 2 | Slopes and cliffs | Derived from the difference `d`: 1 = slope, ≥ 2 = cliff |
| 3 | Slope cost | +1 movement point going up, normal going down (on top of the terrain cost) |
| 4 | Diagonal steps | Legal only if both orthogonal neighbours are steppable from the origin |
| 5 | Cliffs | Impassable both ways |
| 6 | Hit bonus | +2 accuracy when the attacker is higher (`Δh ≥ 1`); no uphill penalty |
| 7 | Melee across heights | Needs `|Δh| ≤ 1` as well as reach: no melee up or down a cliff. Applies to Stabilize, opportunity attacks, Brace, Intercept |
| 8 | Range bonus | +1 range per level above the target, max +3, for anything with a range (abilities, Overwatch) |
| 9 | Damage bonus | None |
| 10 | Line of sight | A cell between A and B blocks sight if it's taller than both; walls always block |
| 11 | Roll display | See M22 |
| 12 | AI | Prefer the higher cell on ties; obey the melee rule |

#### M22. Showing the high-ground bonus ✅ Decided (changes `ELEVATION.md` §5.5)

`ELEVATION.md` recommends a generic list of named modifiers on `AttackRoll`. Since then, 3B.4 and 3B.6 added named fields instead (`ConditionAccuracy`, `ConditionDodge`, `ReactionDodge`), and the feed and round timeline already print them. **Follow that pattern:** `AttackRoll.HeightAccuracy` (wire `heightAccuracy`), shown as "(+2 high ground)" after the accuracy in the timeline's tick details and the feed. A generic modifier list is a refactor worth doing when cover (3D.2) adds a fourth kind, not here. Existing feed strings stay byte-for-byte (the suffix appears only when non-zero).

### All slices

#### M23. Enemy AI: minimal use, still deterministic

| PR | AI change |
|---|---|
| 0 | Allies along a path are no obstacle (B5) |
| 2 | Walks by path (around walls and enemies, through allies and doorways); "nearest enemy" by path cost; an enemy it can't reach at all is ignored for walking |
| 3 | Ranged attacks and ranged / heal / condition abilities only at targets in sight from where its walk ends; Overwatch only when an enemy could move into a cell it can see |
| 4 | A combatant with affinities prefers, among equally good destination cells, the strongest ley cell it can reach; uses `channeled` abilities when they'd trigger, `requiresChanneling` ones only from a ley cell |
| 5 | Nothing new: the pathfinder already avoids costly terrain where a cheaper route exists |
| 6 | Prefers the higher cell on ties; no melee or melee abilities across a cliff |

Seeking high ground or ley points on purpose, and breaking line of sight, are Tier 2 (3D.2).

#### M24. Scenarios with map layers

The scenario format (`Scenarios/README.md`) gains the map file's fields: `terrain` (rows; replaces `grid` when present), and from later PRs `leyPoints` (and `leyAffinities` on combatants), `heights`. Expectations gain `expect.paths` (a mover's walked cells) so path rules are pinned in scenarios as well as in the shared fixtures. Event-log lines gain `no line of sight` and the bonus suffixes.

---

## Order of work

1. **Lock the design decisions in this doc** ✅ done 2026-11-26 (all but M15–M19).
2. **Design spike: ley points.** ✅ done 2026-12-05 (`LEY_LINES.md`); M15–M19 and PR 4 rewritten from it. (a)–(f) decided the same day.
3. **PR 0**: allies pass, no stacking.
4. **PRs 1–6**, in order.

## PR plan

Seven PRs. PR 0 is a small movement fix that doesn't depend on maps and can ship first as a `fix/` branch; it's numbered 0 so the map PRs keep their numbers. Then one PR per slice except 3M.2, which is split in two (walls & pathfinding, then line of sight) because each half is large and testable on its own. In the roadmap's order (3M.1 → 3M.2 → 3M.5 → 3M.3 → 3M.4). Each is playable in Quick Battle on its own.

| PR | Slice | Delivers | Requirements | Content |
|---|---|---|---|---|
| **0. Allies pass, no stacking** | — | Team-aware blocking (B1), backing up off shared cells (B2), whole-step occupancy (B3), the invariant and its property test (B4), AI and playback follow (B5) | G12, G13 | — (existing presets) |
| **1. Large maps & camera** | 3M.1 | Size cap, viewport with pan / zoom / fit / center, playback follow, layered rendering with precomputed cell classes | G1, G2 | **Open Field** preset (48×32) |
| **2. Map files, walls & pathfinding** | 3M.2 | `MapCatalog`, map snapshot, `Encounter.MapId`, GM map picker, `Pathfinder` (C# + TS + shared fixtures) everywhere movement happens, walls drawn, reachable-cell highlight | G3, G4, G5, G10, G11 | **Farmstead** map + preset |
| **3. Line of sight** | 3M.2 | `LineOfSight` (C# + TS + fixtures) in the single reach check, `NoLineOfSight`, out-of-sight targets greyed, AI | G6, G10 | **Ruins** map + preset |
| **4. Ley points** | 3M.5 | Ley points and their overlaps, ley affinities, Channeling as a derived condition, aspect +1, `channeled` / `requiresChanneling` abilities, ley rendering, Channeling preview, AI | G7, G10 | **Wellspring** map + **Ley Points** preset |
| **5. Terrain types** | 3M.3 | Terrain list, costs and flags in the pathfinder, budget in movement points, blocks-sight terrain in line of sight, terrain rendering and legend | G8 | **Marsh** map + preset |
| **6. Elevation** | 3M.4 | Heights, slopes and cliffs in the pathfinder, melee height rule, high-ground hit and range bonuses, sight over terrain, height rendering, AI | G9, G10 | **Hill Fort** map + preset |

Follow the design loop for each PR: rules + scenarios first (`dotnet test server/tests/RpgGame.Rules.Tests`), then server, then client, then E2E. PR 1 is the exception: it's almost all client.

---

## PR 0 — Allies pass, no stacking

A `fix/` PR (e.g. `fix/ally-pass-through`), independent of the map work. Rules-heavy; the server and client changes are small.

### Rules (`server/src/RpgGame.Rules/`)

- `RoundResolver.ResolveMovementPhase`: replace the mover-vs-occupant loop with the whole-step settlement (B3) through one `CanEnter` helper (B1: ally → yes; enemy → only if it leaves this step and not by swapping with the mover; bodies per B1's confirmed choice). Contested cells unchanged.
- After the lockstep loop and before the movement outcomes are built: the back-up pass (B2). Positions in `round.Positions`, `CellsMoved` (steps backed off don't count) and the outcomes' paths are corrected together. Reaction steps already resolved stay resolved (an opportunity attack provoked at a step the mover later backs up from still happened).
- The B4 assertion after each step and after the phase.
- `EnemyAi` (B5).
- Comment quirks 2 and 9 where they're applied; update their entries wherever the quirk list lives.

### Server & client

- Server: nothing structural. `ResolutionFeedFormatter`'s "blocked by" text is unchanged; it may now name the cell holder a mover backed up from.
- Client: playback offsets a token that passes through another (B5); `movementFeedText` unchanged.

### Tests

- **Scenarios** (`server/tests/RpgGame.Rules.Tests/Scenarios/`):
  - `move-stacking-chain-blocked.json` and `move-stacking-chain-blocked-reverse-order.json`: enemies A→B→C with C standing still, in both plan orders; both A and B blocked, nobody shares a cell (the bug).
  - `move-ally-pass-through-standing.json`: a hero walks through a standing ally and ends beyond it.
  - `move-ally-chain-cascade.json`: the same chain as the bug, all allies, each moving one cell: A steps into B's old cell and B onto C's cell (allowed mid-move). B can't stay on C's cell, so it backs up to its start; that cell is now A's, but B reached it first, so A backs up to its own start (B2 cascade). Everyone ends where they began, and nobody shares a cell.
  - `move-ally-swap.json` (allowed) and `move-enemy-swap-blocked.json` (both stay).
  - `move-enemy-following-allowed.json`: a mover steps into a cell an enemy is leaving in the same step, in a line.
  - `move-stop-on-ally-backs-up.json`: the move ends on an ally's cell (target taken, or blocked just beyond it): ends on the last free cell.
  - `move-budget-ends-on-ally-backs-up.json`.
  - `move-reaction-drops-mover-on-ally-cell.json`: a Goblin's opportunity attack drops a hero passing over an ally; the body lands on the last free cell.
  - `move-bodies-still-block.json`: an ally's and an enemy's body both still block (until PR 5).
  - `ai-walks-through-ally.json`.
- **`RoundResolverTests`:** the B4 property test (seeded random states and plans, e.g. 5,000 cases on an 8×8 grid with 2–6 combatants on two teams); `CanEnter` cases.
- **Existing tests:** scenarios without `side` are everyone's enemy, so they keep their blocking, except where two of them swap head-on (now blocked). Run the suite right after the change and fix those case by case, with a comment. `ResolutionServiceCharacterizationTests` and the seeded E2E should not change; if they do, find out why before updating them.
- **E2E:** `quick-battle.spec.ts`: Skirmish, move the Bruiser through the Skirmisher's cell to the cell beyond; playback ends with the Bruiser there.

**Done when:** a hero walks straight through a friend standing in the way, two enemies can no longer walk through each other, no plan order can put two combatants on one cell, and the property test holds.

### What changed in PR 0 ✅

- **Rules:** `CanEnter` (B1) and a fixed-point settlement per step (B3) replace the mover-vs-occupant loop; `BackUpOffSharedCells` (B2) runs after the lockstep loop; `AssertOccupancy` (B4) is `[Conditional("DEBUG")]`, so it throws in tests and is compiled out of Release. A state saved before the fix with two combatants already on one cell is left as it is rather than failing the round. `EnemyAi`'s `blockers` now carry the holder's team so `PathIsClear` passes through allies (ally cells still aren't destinations).
- **Fall step:** a mover dropped on an ally's cell backs up, so its path no longer says which step it fell on. The client timeline (`playback-timeline.ts`) and the scenario event log take that step from the reaction that dropped it; the step beat still plays when the trimmed path is shorter.
- **Client:** a token sharing a cell during playback is nudged 8 px right and up (`GridComponent.tokens` → `overlap`).
- **Tests that moved, with why:** `RoundResolverTests.Quirk2_MoversSwapCells` → `EnemiesCannotSwapHeadOn` + `AlliesSwapCells`. `Char_BlockedByStationaryOccupant_StopsShort` used two monsters (allies in the Api), so the occupant is now a player. `seeded-dice.spec.ts` (Abilities): the Shaman's AI walk now passes through Goblin 1 to (8,9), inside Cleave's area, adding a roll that shifts Mend's (5 → 4) and changes the round's HP.
- **Property test:** 5,000 seeded random rounds on 8×8 with 2–6 combatants on two teams (some bodies), 1–2 moves each.

---

## PR 1 — Large maps & camera (3M.1)

### Rules & server

- `RulesConfig.MaxGridSize = 60`. `BattlePresetCatalog`: `grid` within 5–60 on each axis ("'grid' must be between 5 and 60 on each side").
- Nothing else: `MapEntry`, `MapDto` and `EncounterState` already carry the size.

### Client (`client/src/app/`)

- **New `MapViewportComponent`** (`npx ng generate component features/encounter/map-viewport`, separate template + style files): owns the camera (M3, M4) and hosts the board. `GridComponent` renders inside it (or becomes the board; decide while building, but keep `GridComponent`'s planning logic where it is).
- **Board layers** (M2): background `<canvas>` (PR 1 draws the floor grid lines only, so the layer exists for PR 2 to fill), transparent cell layer with precomputed class sets, existing token layer.
- **Precomputed cell classes:** replace the per-cell `isInRange` / `isInAbilityRange` / `isAbilityMoveTarget` / `isChargePath` / `isThreatened` / `threatTitle` bindings with one `computed()` from the selected combatant, its queue, the armed ability and positions. Tooltips the same way (`Record<cellKey, string>`). The existing logic moves into a pure helper (`grid-highlights.ts`) that's easy to spec.
- **Fixed cell size** (32 px at zoom 1) instead of `repeat(w, 1fr)`; the viewport, not the grid, decides how much is visible.
- **Camera:** pan (drag with click threshold, middle drag, keys), zoom (wheel around pointer, buttons, 0.4–2), Fit, Center on selected (`C`), clamped panning, start-of-encounter framing.
- **Follow** (M4): `ResolutionPlaybackService.focusCells` (signal), filled from `playback-timeline.ts` beats (`PlaybackBeat.focus`); 🎥 toggle in `localStorage`; manual camera input pauses follow until the next round.
- **Tracker:** clicking a combatant row centers on it when its token is off screen.
- `MapState`: no default size assumptions anywhere else (M1). `/preview`: a 40×30 mock map.

### Content

**`open-field.json`** ("Open Field"): 48×32, the party in one corner, two goblin groups far apart (one AI group walks in from the far side, one waits near the middle), so the camera has something to follow.

### Tests

- Client: `grid-highlights` specs (the old per-cell results, now as sets), `MapViewportComponent` (pan threshold vs. click, zoom clamp, fit, center on selected), `playback-timeline` `focus` per beat, `ResolutionPlaybackService` `focusCells`.
- Api: `BattlePresetCatalogTests` for the size limits; `QuickBattleServiceTests` for the Open Field map size.
- **Performance check** (manual, write the result in this doc): a 60×60 preset, a planning click and a full playback round on a mid-range laptop with no dropped frames visible, and a change-detection profile that shows no per-cell method calls.
- E2E: the existing specs unchanged (20×20 fits). New in `quick-battle.spec.ts`: start **Open Field**, use **Center on selected**, plan a move and lock in; the far token is reachable after **Fit**.

**Done when:** Open Field opens framed on the party, you can pan and zoom around a 48×32 map without lag, the camera follows the goblins walking in during playback, and every existing E2E test passes untouched.

### What changed in PR 1 ✅

- **Server:** `RulesConfig.MinGridSize` / `MaxGridSize` (5 / 60); `BattlePresetCatalog` rejects a `grid` outside them ("'grid' must be between 5 and 60 on each side"). New preset `open-field.json` (48×32, order 9): the party top-left, two slow Brace sentries (move 1) mid-field, a raiding party and a Warchief in the far corner.
- **`MapViewportComponent`** (`features/encounter/map-viewport/`) hosts the board: the grid projects its cell and token layers into it (`GridComponent` keeps all the planning logic). The camera toolbar (+ / zoom % / − / Fit / ◎ / 🎥) sits **above** the map rather than over it, so it never covers a cell a click or an E2E test needs; edge pan buttons show only on an axis the board overflows. Camera maths are pure in `camera.ts`, the canvas drawing in `map-render.ts` (PR 1: floor, grid lines, map edge; colours from `--map-floor` / `--map-line` / `--map-edge`).
- **Start framing:** fit when cells stay ≥ 19 px (`MIN_FIT_CELL_PX`), else zoom 1 on the party (GM: the monsters). It is re-applied on resizes and map changes until the camera is first moved (by the user or by follow), so the action bar growing doesn't leave the 20×20 map clipped.
- **Follow:** `PlaybackBeat.focus` holds combatant **ids** (worked out in one pass at the end of `buildTimeline` from every cue the beat carries: `beatFocus`), and `ResolutionPlaybackService.focusCells` turns them into cells from the playback positions as each beat applies.
- **Tracker → camera:** `MapCameraService` (root) carries centre requests; a tracker row click centres on that combatant if it is off screen (any row, not only yours).
- **Cells:** `grid-highlights.ts` (`computeHighlights`) builds every highlight set, the class string and tooltip per cell; `GridComponent.highlights` is one `computed()`. The grid's state moved to signals (`store.selectSignal`, signal-backed inputs and fields) and it is `OnPush`; its `isInRange` / `isThreatened` / … methods stay as lookups for the specs. Cells are 32 px, transparent, highlights semi-transparent over the canvas.
- **Performance check** (headless Chromium in the sandbox, Open Field 48×32, not the mid-range laptop the plan asks for): keyboard panning median frame 16.7 ms, worst 18 ms over 60 frames; a planning click to the plan shown 74 ms. A 60×60 check on real hardware is still to do.
- **E2E:** helpers `fitMap` / `centerOnSelected` (in place of the suggested `focusCell`); the Open Field test checks the far token is off screen at the start, clicks it after Fit, zooms in and centres back on the Bruiser to plan a move. Every existing spec passed unchanged.

---

## PR 2 — Map files, walls & pathfinding (3M.2)

### Rules (`server/src/RpgGame.Rules/`)

- `Map.cs`: `BattleMap` (M6); `EncounterState.Map` (with `GridWidth` / `GridHeight` forwarding). Every constructor call in tests that passes width and height keeps compiling through a helper or a secondary constructor that builds `BattleMap.Open`.
- `Pathfinder.cs`: `Path(map, from, to)`, `Cost(map, from, to)`, `StepCost`, the M8 corner rule, the M9 tie-break; also `Reachable(map, from, budget)` (cells and costs within a budget) for the AI and the client highlight.
- `RoundResolver`: replace `ComputeChebyshevPath` (plain moves, Disengage, ability moves) and the Chebyshev ordering in `DestinationNear` (M11). `IsOnGrid` becomes `map.InBounds(p) && !map.IsWall(p)` in `LegalPrefix`. Delete `ComputeChebyshevPath` once nothing calls it (the shared fixtures pin the open-map equivalence instead).
- `PlanValidator.Validate(start, profile, queue, map, …)` (the map replaces `gridWidth` / `gridHeight`): path costs, unreachable / wall targets (M10).
- `EnemyAi` (M23, PR 2).

### Server (`server/src/RpgGame.Api/`)

- **`Maps/` + `MapCatalog`** (M5), registered before `BattlePresetCatalog`, which resolves `map` (M7). `GET /api/maps` (`MapSummaryDto`; regenerate `openapi.json` by building, then `npm run codegen`).
- `MapEntry` (Redis) gains `MapId`, `Terrain`; `RedisGameState` round-trips them. `EncounterStateLoader` builds the `BattleMap`. `ResolutionService` rewrites the map entry with new positions: it must carry the terrain through (it rebuilds `MapEntry` today, `ResolutionService.cs` ~line 154).
- `Encounter.MapId` + migration `AddEncounterMap`.
- `StartEncounter(joinCode, mapId?)` on `GameHub` / `EncounterService` (unknown id → `ActionRejected`); spawn placement (M7). `QuickBattleService` copies the preset's map.
- `PlanningService` passes the map to `PlanValidator`; the new rejection text.
- `MapDto`: all M6 fields (`npm run contracts:hub`; `ContractShape` updated).

### Client

- `MapState` gains `mapId`, `mapName`, `terrain`, `terrainTypes` (and empty `leyPoints`, `heights` from the contract).
- `rules/pathfinder.ts` (M12) + `pathfinding-cases.spec.ts`. `plan-queue.ts` switches every Chebyshev walk to it (M11); `validatePlan` gets the map in `PlanFacts`; shared plan-validation cases gain map rows.
- Background canvas draws walls (`map-render.ts`). Cells on walls take no clicks and no highlight.
- Move highlight: reachable cells within the movement left; hovering a reachable cell draws the path the server will walk (dotted line on the board). Dash and Charge previews use paths. The threat preview (`provokedBy`) runs on the real path.
- `GmFlowComponent`: map dropdown (blank 20×20 default) from `GET /api/maps` via a new `MapCatalogService` (`ng generate service`).
- `/preview`: a mock map with walls.

### Content

**Farmstead** map (24×20: a house with two doorways, a barn, a low wall line across the field) and preset ("Farmstead": the party outside, goblins in and around the house). The Skirmish, Ambush and other presets stay blank-map so their tests don't move.

### Tests

- **Shared fixtures** `contracts/pathfinding-cases.json` (both sides): open-map paths equal the old Chebyshev path (a dozen from/to pairs), around a wall, through a doorway, no diagonal past a wall corner, unreachable, target is a wall, tie-breaks.
- **Scenarios** (README: `terrain`, `expect.paths`): `map-walk-around-wall.json`, `map-doorway-blocked-by-combatant.json` (M8: the mover stops), `map-budget-counts-path-not-distance.json`, `map-no-corner-cutting.json`, `map-charge-destination-by-path.json`, `map-opportunity-attack-on-path.json`, `ai-walks-through-doorway.json`, `ai-ignores-unreachable-enemy.json`. **Every existing scenario must pass unchanged** (M9).
- `PlanValidator` tests + shared cases (unreachable, wall target, path cost over budget).
- Api: `MapCatalogTests` (shipped maps load; each error names the file, row and column), `BattlePresetCatalogTests` (unknown map, combatant on a wall, `grid` with `map`), `EncounterServiceTests` (map picked, spawns, overflow placement), characterization tests unchanged.
- Integration: `Redis/` round trip of the extended map entry; a `Hub/` round on an `it-walls.json` preset where a move walks around a wall and `EncounterStarted.map.terrain` has the rows (`ContractShape`).
- Client: `pathfinder` specs beyond the fixtures, `plan-queue` specs, grid reachable highlight and path preview, `GmFlowComponent` map picker.
- E2E: Farmstead: move a hero to a cell behind the house; playback walks the path through the doorway (the token visits the doorway cell). Seeded E2E unchanged.

**Done when:** in Farmstead you can't click a wall, the move highlight follows the doorways, the token walks the previewed path around the house, the AI goblins come out through the doorways rather than into walls, a GM can start an encounter on Farmstead, and no existing scenario, characterization or E2E test changed.

### What changed in PR 2 ✅

- **Rules:** `Map.cs` (`BattleMap`, `TerrainType` floor / wall) and `Pathfinder.cs` (`Path`, `Cost`, `PathToward`, `Reachable`, `DistanceField`, `StepCost`, `CanStep`, `PathObstacles`), as M8–M9. `ComputeChebyshevPath` is gone; the open-map equivalence is pinned by the shared fixtures and an all-pairs test. `PlanValidator.Validate` takes a `BattleMap` (an `(int w, int h)` overload builds a blank one, so most tests didn't change).
- **Ally cells as a path's end:** M8 says allies are never a path's end. A move **targeting** an ally's cell still walks there (the ally may leave this tick) and B2's back-up pass settles it, as in PR 0; only the M8 fallback (enemies wall the target off) never picks an ally's cell. Kept PR 0's back-up scenarios as they were.
- **Reported as blocked:** when combatants wall the target off when the route is planned (the M8 fallback), the move is reported as blocked by the first combatant on the map's own path to the target (`RoundResolver.RoutePath`), so the feed and the timeline still say who stopped it ("moves to 3,2 (blocked by Goblin)"). A target the map gives no path to (a wall, off the map) is a stay-put move with no blocker.
- **AI:** "closer to the target" and "nearest enemy" use map-only path costs (walls, not combatants), so on blank maps the choices are unchanged; walks and charges use combatant-aware paths, as the resolver will route them in tick 1. A 60×60 map with walls plans 10 goblins in about 0.1 s, so no distance-field caching was needed.
- **Tests that moved, with why (M9):** where a mover used to walk into a standing enemy or body and stop, it now goes round. `RoundResolverTests`' blocking cases (`Move_BlockedByStationaryOccupant`, `Quirk9_DefeatedCombatantBlocksCell`, `CanEnter_StandingEnemy_Blocks`, `CanEnter_AllyBody_StillBlocks`, `MoveToOwnCell_StillBlocksOtherMovers`) run in a one-cell `Corridor`; `Body_OnAnOpenMap_IsWalkedAround` is new. `BlockedSteps_DoNotUseUpTheMovementBudget` has the blocker step into the path during the tick. `Move_OffGrid_StopsAtGridEdge` → `Move_OffGrid_StaysPut` (no path off the map). The stacking-chain scenarios still end with nobody moving, now reported as blocked at routing (B3's lockstep settlement is pinned by the property test). `move-enemy-swap-blocked` now detours north and the head-on swap is blocked there; `move-bodies-still-block` uses corridors (plus an open-map detour); `move-stop-on-ally-backs-up` has its goblin step in front during the tick. AI: `PathThroughABody_IsAvoided` keeps (0,13) via a detour; `TargetsNearestLivingEnemy…` ends a cell short at (5,2) because it can't cut the body's corner. Characterization: the two blocking cases run in a corridor; the off-grid move stays put. Client: the Dash previews route round the goblin. The seeded E2E didn't change.
- **Scenarios:** `terrain` and `expect.paths` (M24); the eight planned `map-*` / `ai-*` scenarios.
- **Server:** `Maps/` + `MapCatalog` (validation names file, row and column; spawns on floor, distinct), `BattlePresetCatalog` `map` (no `grid` with it; every `at` on floor), `GET /api/maps` (`MapSummaryDto`), `MapEntry.MapId` / `Terrain` + `ToBattleMap()`, `Encounter.MapId` (migration `AddEncounterMap`), `StartEncounter(joinCode, mapId)` with `SpawnPlacement` (spawns in order, then the nearest free floor cells to the last spawn; no spawns → the old rows), `MapDto` with every M6 field (`TerrainTypeDto`, `LeyPointDto`, `AspectsDto` defined now, empty / null until PRs 4–6).
- **Client:** `rules/pathfinder.ts` + `pathfinding-cases.spec.ts`; `plan-queue.ts` on paths (`moveCost`, `cantReachError`; `validatePlan` takes `terrain`); `MapState` gains the map fields; walls on the canvas (`--map-wall`, `--map-wall-edge`), wall cells take no clicks; reachable-cell highlight, Dash and Charge previews and the threat preview by path (`obstaclesFor`), and a dotted **path preview** to the hovered cell (`path-layer` SVG; a forecast once something is queued before it); the GM's map dropdown (`MapCatalogService`); `/preview` has a walled hut and a wall line; `makeMapDto` builder.
- **Content:** **Farmstead** map (24×20: house with east and south doorways, a barn, a low wall with a gap, and a shed) and preset; the shed was added so the E2E test's detour is out of every goblin's reach in round 1.
- **E2E:** Farmstead: a wall cell queues nothing, (16,13) is in range round the shed, hovering it shows the path preview, and the timeline reports "Scout moves 7 cells" (the path, not the 4-cell straight line). Every existing spec passed unchanged.

---

## PR 3 — Line of sight (3M.2)

### Rules

- `LineOfSight.cs`: `Clear(map, a, b)` (M13); a blocking predicate on `BattleMap` (`BlocksSight(p)`: walls now, terrain and height later).
- `RoundResolver.CheckAttackTarget` and its heal / condition twin: line of sight after range (M14); `WastedReason.NoLineOfSight`. `auto` targeting filters by it. Reactions: the watcher's trigger check and the opportunity-attack reactor check include it.
- `EnemyAi` (M23, PR 3).

### Server

- `RulesWireMapping`: `no_line_of_sight`. Feed: "Kestrel's ranged attack on Goblin — no line of sight" (follow the existing out-of-range line's wording; existing strings unchanged).

### Client

- `rules/line-of-sight.ts` + `line-of-sight-cases.spec.ts` (shared fixtures `contracts/line-of-sight-cases.json`).
- While an attack or ability is armed (or for the click-to-attack default), targets out of sight from where the queue's moves end are greyed, with the tooltip; clicking one still queues it (the target may move) but the action bar warns "No line of sight from (x, y) right now".
- Optional, if cheap: holding `Shift` over a cell shades the cells visible from the selected character's planned position (a preview of 3C.1).

### Content

**Ruins** map (pillars, broken walls, a long colonnade) and preset: the Scout with Overwatch and Firebolt, goblin archers behind pillars.

### Tests

- Shared fixtures: open lines, wall in the middle, one-corner graze (clear), two-corner squeeze (blocked), symmetry (every case checked both ways by the test runner), long shallow lines.
- Scenarios: `los-ranged-blocked-by-wall.json` (wasted, cooldown starts for an ability), `los-melee-diagonal-between-walls.json`, `los-cleave-skips-hidden.json`, `los-overwatch-doesnt-see-mover.json`, `los-opportunity-attack-blocked.json`, `los-heal-blocked.json`, `ai-doesnt-shoot-through-walls.json`.
- Api characterization for the new line; client greyed-target specs.
- E2E: Ruins: a ranged attack at a goblin behind a pillar shows "no line of sight" in the feed (stand the Scout so the pillar is between them).

**Done when:** a wall between you and a target stops ranged attacks and abilities (and tells you why), the planning screen shows which targets you can't see, and goblin archers don't shoot through pillars.

### What changed in PR 3 ✅

- **Rules:** `LineOfSight.Clear(map, a, b)` (M13: doubled integer coordinates, a wall blocks when the segment crosses its interior, the corner rule, symmetric, end cells never block) and `BattleMap.BlocksSight` (walls). `WastedReason.NoLineOfSight`. The resolver's `RoundContext.CanSee` joins every reach check (M14): `CheckAttackTarget` (basic melee and ranged, ability attacks, Charge's strike after its run), `CheckHealTarget`, `CheckConditionTarget` (waived with the range for an intercepted attack's condition), Stabilize, `FindAutoTargets`; opportunity attacks need sight of the cell the mover **leaves** (where it was in reach), Brace / Overwatch of the mover's **new** cell, Intercept of the ally; Charge doesn't run at a target it can't see when the move starts (as with range). A combatant with no map position has nothing to block (range still stops it). Planning checks nothing new.
- **AI (M23, PR 3):** every reach and range check also needs sight (a melee strike, so a squeezed diagonal neighbour isn't "in reach"; heals; condition abilities; Cleave's two-enemy count; opportunity attacks it fears; Parry and Intercept). Brace / Overwatch are readied on a walled map only if some floor cell in the trigger's range that the enemy could get to (by distance) is in sight. **Shooting is new:** the AI never planned ranged attacks before, so to meet "goblin archers don't shoot through pillars" a combatant whose loadout has a ranged attack ability (active, aimed at chosen enemies, no move, only ranged attacks and conditions: Firebolt, Twin Shot) is a *shooter*. When its target is out of reach it shoots if it sees it from where it stands (the ability if ready and in range, then basic ranged attacks with the AP left), else walks to the reachable cell that sees it (fewest cells, then nearest, then top-to-bottom; a walk that provokes is skipped) and shoots, else closes in as before and shoots if the walk ends in sight. No shipped enemy had such an ability, so no existing preset or characterization changed.
- **Tests that moved:** `map-charge-destination-by-path` hid the Goblin behind the wall, so the Charge no longer ran (M14). It now uses two single wall corners: the Bruiser sees the Goblin along the diagonal but can't cut the corners on foot, so the charge ends on (2,3), not the straight-line-closest (2,2). Nothing else changed: every shipped preset before PR 2 is a blank map.
- **Scenarios:** the seven planned (`los-ranged-blocked-by-wall`, `los-melee-diagonal-between-walls`, `los-cleave-skips-hidden`, `los-overwatch-doesnt-see-mover`, `los-opportunity-attack-blocked`, `los-heal-blocked`, `ai-doesnt-shoot-through-walls`) plus `ai-shoots-target-in-sight` and `ai-overwatch-not-when-hidden`. `LineOfSightTests` runs `contracts/line-of-sight-cases.json` both ways round, plus an all-pairs symmetry check.
- **Server:** `no_line_of_sight` on the wire; feed "Goblin A's attack on Fighter fails — no line of sight" (the existing "… fails — <reason>" wording, as for heals, conditions and Stabilize). No contract shape changed.
- **Client:** `rules/line-of-sight.ts` + `line-of-sight-cases.spec.ts`; `computeHighlights` returns `outOfSight` (combatant id → "No line of sight from (x, y)") from where the planner's queued moves end: with an ability armed, the targets it may be planned on, otherwise enemies (a click attacks); tokens greyed (`.out-of-sight`) with the tooltip appended, still clickable; the action bar shows "🙈 No line of sight from (x, y) right now" for the first attack or ability in the selected queue whose target is hidden from where the moves before it end (`sightWarning`; Charge skipped, its run is a forecast). `wastedLabel` gains "no line of sight". The optional Shift-to-preview-visible-cells was left out (3C.1 builds vision properly).
- **Content:** **Ruins** map (28×18: a colonnade of pillars across the north, two broken walls, lone pillars in the courtyard) and preset (Bruiser, Skirmisher, Scout with Firebolt, Dash and Overwatch; two goblin archers with Twin Shot behind the colonnade, two goblins, and a Lookout archer). The Bruiser starts at (11,13) so the Lookout's nearest enemy is one it can see: it shoots from its post in round 1 instead of stepping out, which keeps the E2E shot from (14,15) blocked by the pillar at (14,13) (`MapCatalogTests` pins both sight lines).
- **E2E:** Ruins: the Lookout is greyed for the Scout with the tooltip, clicking it queues the attack with the warning, and the feed reads "Scout's attack on Lookout fails — no line of sight". Every existing spec passed unchanged.

---

## PR 4 — Ley points (3M.5)

### Rules

- `BattleMap.LeyPoints` (`LeyPoint(Id, Power, Aspect?, Cells)`) and `LeyAt(p)` → `LeyCell(Power, Aspects)` with the overlap rules (M15); `RulesConfig.Aspects` (names + opposed pairs, sent on `MapDto.Aspects`) and `MaxLeyCooldownReduction = 2`.
- `AffinityDefinition` (`perPower` modifiers + `CooldownReduction`, `HealingDone`); `CombatProfile.Affinities`.
- `RoundContext.Channeling` (combatantId → `LeyCell`), recomputed after each tick's Movement phase and at each movement step (M16). The derived `channeling` condition joins what `ConditionMath` reads; the offensive part uses the action's power (aspect +1), the defensive part and budgets the cell's power. Budgets from start-of-round positions in `EffectiveMovementRange` / `EffectiveMaxAp`.
- `healingDone` on heal effects, `cooldownReduction` on `AbilityUse` and the end-of-round cooldown step (cap 2, min 1) (M17, (b)).
- `AbilityDefinition.Channeled` (`MinPower`, `Aspect?`, `Effects`) and `RequiresChanneling`; `WastedReason.NotChanneling`; `PlanValidator` rule (M18, (e)).
- Remove the `resonanceBonus` / `leyBonus` slots; Channeling's share reported as `AttackRoll.ChannelingAccuracy` / `ChannelingDodge`, `AttackOutcome.ChannelingDamage`, `HealOutcome.ChannelingHealing`.
- `EnemyAi` (M23, PR 4): ley tie-break; uses `channeled` abilities when they'd trigger and `requiresChanneling` ones only from a ley cell.

### Server

- `Ley/affinities.json` + `AffinityCatalog`; `CombatProfileCatalog` resolves `leyAffinities`; `BattlePresetCatalog` accepts the override; `CombatProfileMapping` maps them. Migration `AddLeyPoints` (model snapshot only).
- `MapCatalog`: `leyPoints` (M15 validation). Redis map entry and `MapDto` carry `LeyPoints` and `Aspects`; `ResolutionService` carries them through when it rewrites the map entry.
- `AbilityCatalog`: `channeled` / `requiresChanneling` replace `resonanceScaling`; aspect list without `shadow`; `AbilityMapping.ToRules`.
- `abilities.json`: Firebolt, Mend and Ley Burst as in M19. `profiles.json`: affinities as in M17.
- `PlanningService` passes the map to `PlanValidator` for `requiresChanneling`; planning rows' effective `movementRange` / `maxAp` include Channeling.
- Feed: the "(+n channeling)" suffix and the `not_channeling` wasted line (M18, (d)).
- Hub: `AttackResult` / `HealResult` gain the Channeling fields; `CombatantDto` / `PlanningCombatantDto` gain `leyAffinities` (name, description, per-power modifiers, for tooltips); `AbilityDto` gains `channeled` and `requiresChanneling`. `npm run contracts:hub`; `ContractShape` updated.

### Client

- `rules/ley-field.ts` (compile the list to cells, M15) + `ley-field-cases.spec.ts` on the shared fixture.
- Background canvas (`map-render.ts`): soft glow per ley cell, colour by aspect (white for raw), intensity by power; line-shaped ley points drawn as a band along their staircase; two aspects in one cell striped. Id label on hover.
- Cell tooltip: "Heart — raw ley energy, power 3"; "Grove — life, power 2 · Stream — water, power 1"; while planning, also what the selected character would get there.
- Channeling preview (a pure `channeling-preview.ts`): for where the queued moves end, the action bar shows "⚡ Channeling Heart (Ravager): +3 melee damage"; ability tooltips add the bonus and any `channeled` effect that would trigger; works for enemies' tooltips too.
- `AbilityBarComponent`: a `requiresChanneling` ability is disabled with a reason unless the queue puts its user on a ley cell (`plan-queue.ts`, shared plan-validation rows).
- Condition chips: Channeling as a ⚡-styled chip, live during playback as tokens step on and off (`ResolutionPlaybackService` derives it from positions and the map, as the server does).
- Round timeline tick details: "(+3 Channeling)" after the accuracy, dodge or damage.
- `/preview`: a mock map with ley points.

### Content

Wellspring map and the Ley Points preset (M19).

### Tests

- Shared fixture `contracts/ley-field-cases.json` (shapes, staircase, walls skipped, overlaps: same aspect, opposed, non-opposed, raw + raw, ties).
- Scenarios (README: `leyPoints`, `leyAffinities` on combatants): `ley-ravager-melee-damage.json`, `ley-marksman-ranged-accuracy.json`, `ley-warden-dodge.json`, `ley-strider-budget-from-round-start.json`, `ley-mender-heal-bonus.json`, `ley-adept-cooldown-min-1.json`, `ley-two-affinities-sum.json`, `ley-cooldown-cap-2.json`, `ley-no-affinity-no-bonus.json`, `ley-left-before-attack-no-bonus.json` (moved off in the same tick), `ley-reaction-uses-step-position.json`, `ley-aspect-plus-one-for-matching-ability.json`, `ley-non-opposed-overlap-both-aspects.json`, `ley-opposed-overlap-strongest-wins.json`, `ley-channeled-applies-condition.json`, `ley-channeled-needs-min-power.json`, `ley-requires-channeling-wasted-off-node.json`, `ley-downed-no-channeling.json`, `ai-prefers-ley-point.json`.
- `PlanValidatorTests` via the shared plan-validation rows (`requiresChanneling`, Strider's budget).
- Api: `MapCatalogTests` (ley point validation), `AffinityCatalogTests`, `CombatProfileCatalogTests` / `BattlePresetCatalogTests` (`leyAffinities`), `AbilityCatalogTests` (`channeled`, `requiresChanneling`, no `shadow`, no `resonanceScaling`), characterization (suffix; old lines unchanged), integration: the map entry round-trips `leyPoints`.
- Client: canvas render smoke spec, `channeling-preview` specs, chip specs.
- E2E: Ley Points: the Bruiser attacks from the heart; the feed shows "+3 channeling".

**Done when:** in Ley Points, the Bruiser hits harder from the heart and the Scout hits more often there, both say why, the Skirmisher's Mend heals more in the grove and makes Regenerating there, Firebolt burns longer from the forge, the tooltips show each bonus before you commit (yours and the goblins'), and the goblin Shaman takes the forge when it's free.

### What changed in PR 4 ✅

- **Rules (`Ley.cs`):** `LeyShape`, `LeyPointSpec` (as authored), `LeyPoint.FromSpec(spec, map)` (cells expanded on floor; lines: each segment takes max(|dx|, |dy|) steps, cell i rounded half away from zero in integers, a diagonal step first adds the cell beside it on the same row, so a line is a staircase), `LeyField.Compile` (power = the highest there; strongest point per aspect; of two opposed aspects the stronger stays, a tie to the one listed first; the rest all stay), `LeyCell(Power, Aspects)`. `BattleMap.WithLeyPoints(specs)`, `LeyPoints`, `LeySpecs`, `LeyAt(p)`, `HasLey` (compiled once per map; equality includes the specs). `RulesConfig.Aspects`, `OpposedAspects`, `OppositeAspect`, `MaxLeyCooldownReduction = 2`, `MaxLeyPower = 4`, `MaxLeyPointPower = 3`. `AffinityDefinition(Id, Name, Description, PerPower, CooldownReduction, HealingDone)`; `CombatProfile.Affinities`. `Channeling` (the only place that works it out): `CellOf`, `PowerFor(cell, ability)` (aspect + 1, max 4), `Conditions(affinities, power)` — **one derived `ActiveCondition` per affinity**, all with id `channeling` and the same name ("Channeling: Ravager, Marksman"), because a single `Modifiers` has one attack-kind filter and Ravager (melee damage) + Marksman (ranged accuracy) need two; `ConditionMath` sums them like any list — `CooldownReduction` (capped), `HealingDone`, `WithBudget` (conditions + Channeling at the cell's power, for movement and AP from the start of the round). `ConditionMath.DamageDealtBonus` now respects the modifier's attack kind (no shipped condition combined the two, so nothing moved; `conditions.json` may now pair `attackKind` with `damageDealt`).
- **Resolver:** `RoundContext.ChannelingCell` / `ChannelingFor` / `ActionPower` read the live positions, so Channeling follows every movement step and the end of each tick's Movement phase without a separate recompute; Downed / Stable / Dead never Channel. Each attack adds the attacker's Channeling at the power for that attack and the target's at the cell's power, kept apart from conditions: `AttackRoll.ChannelingAccuracy` / `ChannelingDodge`, `AttackOutcome.ChannelingDamage` (attacker's damage dealt + the target's damage-taken share); `ConditionDamage` and every existing number are unchanged when nobody Channels. Heals add `HealingDone` (`HealOutcome.ChannelingHealing`). A cooldown cut is worked out where the caster stands when the ability's tick is reached (prepared reactions included) and carried on `AbilityUse.CooldownReduction` / `PreparedReaction.CooldownReduction` to the end of round (cooldown − cut, at least 1). `AbilityDefinition.Channeled` (`ChanneledEffects(MinPower, Aspect, Effects)`) is decided after the tick's movement (`ChanneledTriggers`: standing on a cell, affinities not needed); its attacks and heals join the Attack phase and its conditions the Effects phase, after the ability's own. `RequiresChanneling`: if the channeled effects don't trigger the use is wasted (`WastedReason.NotChanneling`), nothing resolves, and the cooldown has started. Periodic effects include Channeling where the combatant stands at the end of round (no shipped affinity has one). Budgets: `RoundContext` cuts AP and sets the movement budget from `Channeling.WithBudget` at the start of the round. The `resonanceBonus` / `leyBonus` slots are gone.
- **`PlanValidator`:** adds Channeling at `start` to the budgets itself (callers pass only stored conditions), and rejects an ability that requires Channeling unless the moves queued before it end on a ley cell (`NeedsLeyPoint`: "{Ability} needs its user on a ley point"; checked after the ability's own checks, before Rooted and AP). Shared rows in `contracts/plan-validation-cases.json` (`leyPoints`, `affinities`).
- **AI (M23, PR 4):** budgets include Channeling; among equally close walk destinations (and shooting spots of equal walk cost) one with affinities takes the strongest ley cell; an ability that requires Channeling is only used from a ley cell (`Ready` takes the cell it would be used from); multi-target checks look at channeled effects too.
- **Server:** `Ley/affinities.json` + `AffinityCatalog` (the condition modifier vocabulary, now shared through `ConditionCatalog.ValidateModifiers`, plus `cooldownReduction` / `healingDone` 0–5; no blocks; a repeated or unknown id in a profile or preset is rejected), loaded by `CombatProfileCatalog.FromAppDirectory`. `leyAffinities` on profiles (stored on `CombatProfileValues.LeyAffinities` only when there are some) and as a preset override (`[]` = none). `AbilityCatalog`: `channeled` (minPower 1–4, a known aspect, no moves or reaction effects, not on prepared abilities) and `requiresChanneling` (needs a `channeled` block; then `effects` may be empty); `resonanceScaling` is now refused with a message pointing at `channeled`. Map files' `leyPoints` (`LeyPointFile.Validate`: unique ids, shape, power 1–3, aspect, `at` / radius 1–3 / two or more waypoints on the map, at least one floor cell); the Redis map entry stores them as authored (`MapEntry.LeyPoints`, `LeyPointEntry`) and `ToBattleMap` rebuilds the field; `MapDto.LeyPoints` and `MapDto.Aspects` (always sent). Planning rows' `movementRange` / `maxAp` include Channeling at the combatant's position (`CombatantDtos.Planning(…, position, map)`), as do the resolved queues' AP and the auto lock-in of combatants who can't act; `PlanningService` always loads the map. Feed: " (+3 channeling)" after the damage and conditions suffixes, "for 7 (+2 channeling)" on heals, and "Mira uses Ley Burst, but isn't on a ley point" (`not_channeling`); every older line is byte-for-byte unchanged (the characterization tests didn't move). Hub: `AttackResult.ChannelingDamage`, `AttackRollDto.ChannelingAccuracy` / `ChannelingDodge`, `HealResult.ChannelingHealing`, `AbilityDto.Channeled` (`AbilityChanneledDto`: min power, aspect, a description and the conditions it applies) / `RequiresChanneling`, `CombatantDto` / `PlanningCombatantDto.LeyAffinities` (`LeyAffinityDto`). EF: owned-JSON mapping for the new nested types (`ConfigureEffect` / `ConfigureModifiers` helpers) and the snapshot-only migration **`AddLeyPoints`**.
- **Content:** six affinities (all +1 per power); Bruiser and Brute Ravager, Scout Marksman, Skirmisher Mender, Grunt none. Firebolt: `channeled` flame 3 → Burning 2 on a hit. Mend: tag `life`, `channeled` life 3 → Regenerating 1. **Ley Burst** (2 AP, cooldown 3, auto, enemies within 1, d6 + 2, can't miss, requires Channeling, min power 1), given only in the preset. **Wellspring** map (24×18: heart raw 3, forge flame 2 area, grove life 2 area, stream water 1 line through the grove, barrow death 1 line across its edge, a few rocks) and the **Ley Points** preset: Bruiser on the heart next to a Thrall (Dodge 1, for the E2E), Scout (Firebolt, Twin Shot, Dash), Skirmisher in the grove (Mender + Strider; Mend, Ley Burst, Dash); a Shaman (Adept, Mend) who walks onto the forge, a Firestarter (Adept, Firebolt) standing on it, a Brute and two Grunts. Warden is only in scenarios.
- **Client:** `rules/ley-field.ts` (the twin of `LeyPoint.FromSpec` + `LeyField.Compile`, compiling with the server's aspect table; each cell also lists the ley points covering it) + `ley-field-cases.spec.ts`; `rules/channeling-preview.ts` (power for an action, channeled triggers, affinity bonus in words, cell names and descriptions, the action bar line, ability tooltip notes, budget notes, the Channeling chip). `MapState.aspects` and the memoized `leyField` selector. Canvas: each ley cell glows in its aspect's colour (pale gold for raw), brighter with power, striped for two aspects; line-shaped ley points get a band through their cells. Cell tooltips: "Heart — raw ley energy, power 3", with "(overwhelmed here)" for an opposed aspect, plus what the selected character would get there. Action bar: "⚡ Channeling Heart (Ravager): +3 melee damage" for where the queued moves end; "+2 Channeling" in the AP / movement notes. Ability bar: a `requiresChanneling` ability is disabled off a ley cell ("Needs you on a ley point"; the GM's planner leaves it to the server), and tooltips add the bonus at the ability's power and whether its channeled effect would trigger. Chips: Channeling as a gold ⚡ chip with no duration, derived by `ResolutionPlaybackService.conditionsOf` from where playback shows the token, so it comes and goes as tokens step on and off. Round timeline: "(+3 Channeling)" after accuracy, dodge, damage and healing. `/preview`: ley points on the mock map and a Ravager. `validatePlan` takes the compiled field (`PlanFacts.ley`). Enemies' affinities are shown like the party's (L17).
- **Tests:** shared fixture `contracts/ley-field-cases.json` (19 cases, expectations generated by an independent reference and run by both sides); the 19 planned scenarios; `LeyFieldTests`; plan-validation rows; Api: `AffinityCatalogTests`, map / preset / profile / ability catalog cases, the Shaman-takes-the-forge check, `ResolutionServiceLeyTests` (suffixes, rolls, not_channeling, the map keeping its ley points); integration: the map entry round-trips `leyPoints`; client: ley field, Channeling preview, render, chips, playback chip, ability bar, plan-queue, round timeline, map state. E2E: Ley Points (the Channeling line, the cell tooltip, the tracker chip and "(+3 channeling)" in the feed).

---

## PR 5 — Terrain types (3M.3)

### Rules

- `RulesConfig.Terrain` (M20); `BattleMap.TerrainAt`, `BlocksMovement`, `BlocksSight` from it.
- `Pathfinder.StepCost`: the entered cell's cost; blocks-movement cells impassable and not cut past. `LegalPrefix` stops before a step the points left can't pay for.
- `LineOfSight`: blocks-sight terrain.
- Bodies (B1, M20): `StepCost` adds the body cost on a cell with a Downed, Stable or Dead combatant; the B3 occupancy check lets movers through bodies; B2's back-up treats a body's cell as taken.
- `PlanValidator`: movement points; the cost message.

### Server

- `MapCatalog` accepts the terrain codes; `MapDto.TerrainTypes` lists the full table from `RulesConfig.Terrain`.
- Planning rows: `movementRange` labelled as movement points in the docs only (no wire change).

### Client

- `pathfinder.ts` uses `terrainTypes` from the map (never its own table), so the shared fixtures stay the only source of truth for behaviour.
- Background canvas: per-type fills / patterns (water ripples, rough dots, thicket hatch, chasm dark); a legend toggle in the viewport; tooltip "Shallow water — costs 2".
- Action bar: "🦶 4 movement left"; the move highlight shades cells by remaining points (optional).

### Content

**Marsh** map (shallow water channels, a deep-water pool, rough banks, thickets, a plank bridge of floor across deep water) and preset.

### Tests

- Shared fixtures: costly cells, a cheaper long way round vs. an expensive short way (cheaper wins), a step that can't be paid for, corner cutting past deep water, thicket blocks sight but not movement, chasm blocks movement but not sight.
- Scenarios: `body-passable-costs-extra.json` (ally and enemy bodies), `body-cant-end-on.json`, `body-path-prefers-cheaper-way-round.json`, `terrain-water-costs-2.json`, `terrain-cheaper-route-wins.json`, `terrain-stops-short.json`, `terrain-chasm-sight-not-move.json`, `terrain-thicket-hides.json`, `terrain-charge-in-points.json`, `ai-goes-around-marsh.json`.
- `PlanValidator` shared cases (points over budget). Client legend and tooltip specs.
- E2E: Marsh: a move across shallow water reaches half as far (the highlight shows it).

**Done when:** you can step over a fallen friend or foe at a cost, water and rough ground halve how far you get, the AI goes round the marsh when that's cheaper, chasms can be shot across but not crossed, thickets hide whoever is behind them, and the client and server agree on every path (fixtures green on both sides).

### What changed in PR 5 ✅

- **Rules (`Map.cs`):** `TerrainType` is the full M20 table (`All`, also `RulesConfig.Terrain`; `ForCode`): floor `.` 1, wall `#`, rough ground `,` 2, shallow water `~` 2, thicket `T` 2 (blocks sight), deep water `=` and chasm `x` (block movement, not sight). `BattleMap` stores a terrain per cell: `TerrainAt`, `MoveCost`, `BlocksMovement`, `IsPassable` (= not blocking movement), `BlocksSight` (from the table), `HasSightBlockers`, `IsPlain` (all floor); `Parse` accepts every code and names the row, column and the codes allowed. `RulesConfig.BodyMoveCost = 1`.
- **Pathfinder:** `StepCost(map, a, b, obstacles?)` = the entered cell's cost (diagonal or not) + `BodyMoveCost` on a body; `CostOf(map, path, obstacles)`. `PathObstacles` gains `Bodies` (a subset of `NoEnd`): `PathObstacles.For` puts every combatant out of the fight there instead of in `Blocked`, so bodies are passable at a cost, never a path's end, and don't stop corner cutting. Blocks-movement terrain is impassable and can't be cut past (through `IsPassable`). The search, tie-break and walk are unchanged: Dijkstra with real costs.
- **Resolver:** the movement budget is points (`RoundContext.MovementSpent`); `LegalPrefix` stops before a step that costs more than the points left and returns each step's cost, carried on the `Mover` (`StepCosts`) so taken steps add their cost and B2's back-up gives it back. `CanEnter` lets movers through bodies (B1); B2's back-up already treats a body's cell as taken (it was there first, reached at step 0); the B4 assertion allows a mover on a body's cell mid-move. Dash's and Charge's `maxCells` cap points; Charge's `BonusIfMoved` still counts cells (`AbilityCellsMoved`). `LineOfSight` reads `BlocksSight` (thickets) and skips the work on maps with no sight blockers.
- **`PlanValidator`:** moves cost points; over budget is now "(x, y) costs 6 movement; you have 4 left." (`PlanValidator.OverBudget`, replacing "Moves this round exceed maximum range (n squares)." everywhere), Dash over its cap "Dash moves at most 3 movement; (x, y) costs 4." (`AbilityOverBudget`); Charge's estimate walks the map path until in reach, stopping before a step the cap can't pay for. Planning still ignores bodies (lenient; the resolver charges for them).
- **AI:** nothing new in the rules it follows (the pathfinder's costs do it); its own "clear path" check lets a walk cross a body (never end on one), "nearest enemy" uses path cost whenever the map isn't plain floor, and Charge checks the path's cost against its cap.
- **Server:** `MapCatalog` and `BattlePresetCatalog` accept the codes; a spawn or `at` that can't be stood on says what it is ("can't be stood on (Deep water)"); GM spawn placement skips every blocks-movement cell. `MapDto.TerrainTypes` already carried `TerrainType.All` (no wire change). Ability and condition descriptions say "movement" instead of "cells of movement"; `abilities.json`'s header documents `maxCells` as points.
- **Contracts:** new `contracts/terrain-types.json` (the table and `bodyMoveCost`; `PathfinderTests.TerrainTable_MatchesTheFixture` pins it to the server, the client specs path and see with it). `pathfinding-cases.json` gains `bodies` and 16 terrain / body cases (expectations computed by the server pathfinder and checked by hand); `line-of-sight-cases.json` 7 terrain cases; `plan-validation-cases.json` 8 terrain cases and the new messages.
- **Client:** `rules/pathfinder.ts` takes the server's table on the grid (`BattleGrid.types`, `gridFromTerrain(rows, types)`, `gridFor`; only floor and wall without it): `terrainAt`, `blocksMovement`, `stepCost` with terrain and `BODY_MOVE_COST`, `costOf`, `hasSightBlockers`, `describeTerrain`; `PathObstacles.bodies`. `line-of-sight.ts` reads `blocksSight`. `MapState.terrainTypes` / `MapState.grid` (memoized). `obstaclesFor` puts bodies in `bodies` + `noEnd`. `plan-queue.ts`: points everywhere, the new messages (`overBudgetError`, `abilityOverBudgetError`), Charge's estimate by cost, `PlanFacts.terrainTypes`. Canvas: a fill and pattern per type (ripples on water, dots on rough ground, hatching on thickets, a dark chasm; `TERRAIN_STYLES`, looks only); a **Legend** toggle in the viewport toolbar lists the map's terrain (`terrainLegend`); cell tooltips "Shallow water — costs 2"; blocks-movement cells take no clicks; the action bar shows "🦶 4 movement left". Builders carry the full table (`TERRAIN_TYPES`, pinned to the fixture).
- **Content:** **Marsh** map (28×20: a shallow marsh in rough banks, a channel, a deep pool with a plank bridge, thickets, a stream, a ruined hut) and preset (Bruiser on the shore for the E2E, Scout with Twin Shot and Dash; four goblins incl. an archer behind thickets and a Brute).
- **Tests:** scenarios `body-passable-costs-extra`, `body-cant-end-on`, `body-path-prefers-cheaper-way-round`, `terrain-water-costs-2`, `terrain-cheaper-route-wins`, `terrain-stops-short`, `terrain-chasm-sight-not-move`, `terrain-thicket-hides`, `terrain-charge-in-points`, `ai-goes-around-marsh` (`move-bodies-still-block` removed: quirk 9 is gone); old body tests rewritten (corridor bodies are crossed; an open-map body is stepped round diagonally; the AI test now reaches its target); Api: `MapCatalogTests` (Marsh cells, every code), preset/catalog messages, characterization `Char_Bodies_CanBeSteppedOverButNotEndedOn` (replaces quirk 9's); client: pathfinder / line-of-sight / plan-validation shared cases with the table, terrain and body highlights, legend, render, tooltips, plan-queue points. E2E: Marsh (two cells into the water in reach, three not, four dry cells are; tooltip, legend, "🦶 0 movement left" after the move).

---

## PR 6 — Elevation (3M.4)

### Rules

- `BattleMap.HeightAt`; `EdgeKind(a, b)` (flat / slope / cliff).
- `Pathfinder.StepCost`: +1 going up a slope, cliffs impassable, the diagonal rule (`ELEVATION.md` §4.1).
- Reach: one helper, `InMeleeReach(map, a, b)` = Chebyshev ≤ `MeleeReach` and `|Δh| ≤ 1`, used by every melee check (attacks, abilities, Stabilize, opportunity attacks, Brace, Intercept, `DestinationNear`).
- Range: `+min(3, Δh)` when `Δh > 0`, in the one range check.
- Hit check: `AttackRoll.HeightAccuracy` = +2 when `Δh ≥ 1` (M22).
- `LineOfSight`: a cell taller than both ends blocks.
- `EnemyAi` (M23, PR 6).

### Server

- `MapCatalog`: optional `heights` (same size as `terrain`, digits; combatant cells on floor). Redis map entry `heights`; `MapDto.Heights`.
- Feed: "(+2 high ground)" after the roll where rolls are shown; `heightAccuracy` on the hub roll record.

### Client

- `pathfinder.ts` and `line-of-sight.ts`: the height rules (fixtures).
- Background canvas: shading by level, thick cliff edges, uphill chevrons on slope edges; a height-numbers overlay toggle; height in the cell tooltip.
- Planning: ▲ on targets you'd attack with high ground from where your queue ends; melee targets across a cliff greyed ("Can't reach across a cliff").
- Round timeline: "(+2 high ground)" in the roll details.
- `/preview`: a mock hill map.

### Content

**Hill Fort** map (`ELEVATION.md` §8's example, enlarged to about 28×20) and preset: goblins hold the fort, the party starts below.

### Tests

- Shared fixtures: slope costs up and not down, cliff impassable, diagonal past a cliff corner, sight over a low ridge from above, blocked behind a ridge from below, symmetry.
- Scenarios: `height-slope-costs-up.json`, `height-cliff-blocks.json`, `height-melee-across-cliff-wasted.json`, `height-high-ground-hit-bonus.json`, `height-range-bonus.json`, `height-ridge-blocks-sight.json`, `height-opportunity-attack-across-slope.json`, `height-no-oa-across-cliff.json`, `ai-prefers-high-ground.json`, `ai-no-melee-across-cliff.json`.
- Api characterization (the suffix; old lines unchanged); `MapCatalogTests` for `heights`.
- E2E: Hill Fort: attack down the slope; the feed shows "+2 high ground".

**Done when:** in Hill Fort, climbing the slope costs more, the cliff can't be crossed or meleed across, attacking from the walls shows +2 high ground, the ridge hides whoever's behind it from below, and the goblins hold the higher cells.

### What changed in PR 6 ✅

- **Rules (`Map.cs`, new `Elevation.cs`):** `BattleMap.WithHeights(rows)` (one digit 0–9 per cell, the terrain's size; errors name the row and column; all-zero rows = flat), `Heights` (rows as authored), `HasHeights`, `HeightAt(p)`; `IsPlain` now also needs a flat map; heights survive `WithLeyPoints` and count for equality. `Elevation` holds every height rule that isn't a path or a sight line: `Edge(map, a, b)` (`EdgeKind` Flat / Slope / Cliff), `HeightAbove`, `InMeleeReach(map, a, b, reach)` (Chebyshev ≤ reach and `|Δh|` ≤ `RulesConfig.MaxMeleeHeightDifference` 1), `RangeBonus` (+1 a level above, max `RulesConfig.MaxHeightRangeBonus` 3), `WithinRange`, `Accuracy` (`RulesConfig.HighGroundAccuracy` 2 when higher). `RulesConfig.SlopeUpCost = 1`.
- **Pathfinder:** `StepCost` adds `SlopeUpCost` going up one level; `CanStep` refuses a cliff and a diagonal past a cliff corner (both orthogonal cells must be steppable from the origin, ELEVATION.md §4.1). **Line of sight:** a cell taller than both ends blocks (the corner rule applies to it too); a flat map with no sight blockers still skips the work.
- **Resolver:** `RoundContext.InMeleeReach(a, b, reach)` and `WithinRange` (with the range bonus) are the only reach / range checks: basic melee and melee ability attacks (`CheckAttackTarget` gains `melee`), Cleave's auto targets (melee reach for an ability with a melee attack), Stabilize, opportunity attacks (leaving melee reach, heights counted), Brace (`EnemyEntersReach`), Overwatch (range + bonus; a null range is melee reach), Intercept (melee reach), Charge's start (range + bonus) and `DestinationNear` (only cells in melee reach of the target, so Charge goes round to the slope). `AttackRoll.HeightAccuracy` (+2 or 0, part of `Accuracy`) from where both stand when the attack rolls.
- **AI:** height-aware reach and range everywhere (adjacent enemy, abilities, heals, conditions, shooting spots, Provokes, Intercept); among equally good walk destinations and shooting spots it takes the higher cell (after the ley preference). `PlanValidator`'s Charge estimate stops on the first cell in melee reach with heights counted.
- **Server:** map files take optional `heights` (`MapCatalog`, failing with the row and column); the Redis map entry stores `heights` rows; `MapDto.Heights` (by row then column, null when flat); `BattlePreset.Heights`. Feed: " (+2 high ground)" after the target's name on a hit or a miss ("Goblin strikes Mira (+2 high ground) for 4 damage …", "Brakka's Power Strike misses Goblin (+2 high ground)", "Goblin's opportunity attack on Mira (+2 high ground) hits …"); older lines unchanged. Wire: `AttackRollDto.heightAccuracy`.
- **Contracts:** `terrain-types.json` gains `elevation` (`slopeUpCost`, `maxMeleeHeightDifference`, `highGroundAccuracy`, `maxHeightRangeBonus`), pinned by `PathfinderTests.TerrainTable_MatchesTheFixture` and the client specs; `pathfinding-cases.json` +10 height cases, `line-of-sight-cases.json` +10, `plan-validation-cases.json` +2 (each takes optional `heights` rows).
- **Client:** `rules/pathfinder.ts` (`BattleGrid.heights`, `parseHeights`, `heightAt`, `hasHeights`, `edgeKind`, `SLOPE_UP_COST`, the slope cost and the cliff rules), `rules/line-of-sight.ts` (taller than both ends), new `rules/elevation.ts` (`inMeleeReach`, `acrossCliff`, `rangeBonus`, `withinRange`, `heightAccuracy`); `MapState.heights` (all-zero = null) and `MapState.grid` with heights; `PlanFacts.heights`; `provokedBy` and the Charge estimate count heights; a click on a token is melee only if melee reaches it (across a cliff it queues a ranged attack). Planning: ▲ badge on targets you'd hit from above ("▲ High ground from (x, y): +2 to hit"), targets across a cliff greyed while a melee ability is armed ("Can't reach across a cliff"; with none, the tooltip says a click shoots instead); cell tooltips add "Height n". Canvas: each level a step lighter, thick dark cliff edges, uphill chevrons on slope edges, a **Heights** toolbar toggle that prints each cell's level. Round timeline: "(+2 high ground)" in the roll details. `/preview`: a stepped hill and a mesa.
- **Content:** **Hill Fort** map (28×20: a plateau at height 2 walled on its north and east, a lookout tower at 3, a slope ring at 1 with rough ground on the south side, a cliff on the west face, a ridge at x = 9, thickets) and preset (the Bruiser on the knoll (4,15) above the Dodge-1 Sentry for the E2E; Scout with Twin Shot and Dash, Skirmisher; goblin archers on the tower and the cliff edge, two goblins and a Brute on the plateau).
- **Tests:** scenarios `height-slope-costs-up`, `height-cliff-blocks`, `height-melee-across-cliff-wasted`, `height-high-ground-hit-bonus`, `height-range-bonus`, `height-ridge-blocks-sight`, `height-opportunity-attack-across-slope`, `height-no-oa-across-cliff`, `ai-prefers-high-ground`, `ai-no-melee-across-cliff` (the event log adds " (+2 high ground)" to attack lines); `ElevationTests`; Api `MapCatalogTests` (Hill Fort cells, `heights` validation), characterization `Char_HighGround_AddsTwoToHit_AndSaysSoAfterTheTarget` and `Char_MeleeAcrossACliff_IsOutOfReach`; Redis `Map_keeps_its_heights`; client: shared-fixture specs with heights, `elevation.spec.ts`, grid highlights (▲, cliff, slope range), map render (shading, edges), round-lanes roll detail. E2E: Hill Fort (heights in tooltips, ▲ on the Sentry, the Heights toggle, the feed's "(+2 high ground)").

---

## Not in this phase

- **Doors** (open / closed / locked, an Open action) → 3D.4, or a slice of their own pulled forward if doorway gaps feel thin after PR 2.
- **Walls on cell edges** → not planned (cell walls decided).
- **Destructible walls, hazard cells, terrain that changes, ley points that move or change, ley lines (linked ley points), character aspects and ley points that harm** → 3D.4 (`LEY_LINES.md` §10).
- **Vision and fog** → 3C.1, which reuses `LineOfSight.Clear`. Whether high ground extends vision range is a 3C.1 question.
- **Cover** (combatants or low walls giving Dodge) → 3D.2; the generic roll-modifier list comes with it (M22).
- **Passing through enemies** (a `passThroughEnemies` ability or condition flag, B1) → when content needs it.
- **Player-drawn paths** → still a UI enhancement; the path preview in PR 2 makes the server's choice visible, which may be enough.
- **Falling, climbing down cliffs, knockback, flying, multi-storey buildings** → `ELEVATION.md` §11.
- **A visual map editor** → not planned; maps are text files.
- **Ley points changing AP costs or ranges** → after playtesting (an affinity could add it); **creating or destroying ley points** → 3D.4.
- **Minimap** → PR 1 only if cheap.
- **Canvas / WebGL tokens** → only if maps beyond 60×60 are ever needed.

---

## Docs to update

At the end of each PR, as the feature lands:

- `CLAUDE.md`: Current Status; Rules description (`BattleMap`, `Pathfinder`, `LineOfSight`, ley points, affinities and Channeling, terrain, heights, the reach helper); Redis `encounter:map` fields; `Encounter.MapId`; hub method `StartEncounter(joinCode, mapId?)` and `MapDto`; `GET /api/maps`; Quick Battle presets and the `map` field; components (`MapViewportComponent`, canvas layer, `map-render.ts`, `rules/` client folder); shared contracts (`pathfinding-cases.json`, `line-of-sight-cases.json`); migrations count; Documentation list (add this doc).
- `ROADMAP_STRATEGIC.md`: each 3M slice's status block; Open Design Decisions rows for paths agreement, map size cap and GM map source → Design Decisions Log; Log rows for M8 (combatants don't change paths), M9, M13, M20, M22 and the ley points spike (L1–L19); the Grid size and Terrain movement cost rows in Tuning Defaults; `MovementRange` in the Combat Profile Values table ("movement points").
- `TICK_RESOLUTION.md`: Decision 6 (path-based movement: allies pass through, enemies block, no head-on enemy swaps, nobody ends on a shared cell (PR 0); the pathfinder, tie-break, no corner cutting; quirk 8 resolved); the tick-loop pseudocode (Channeling recomputed after Movement).
- `ABILITIES.md`: A4 (line of sight in the single reach check; the height range bonus), `maxCells` as movement points.
- `MAGIC_SYSTEM.md`: already points to `LEY_LINES.md`; implementation sequencing table marks.
- `LEY_LINES.md`: status → built, and any change made during implementation.
- `DEFEAT_AND_INCAPACITATION.md`: bodies (quirk 9, its open question 8): passable at a movement cost from PR 5, never a place to end a move.
- `ELEVATION.md`: status → locked, with M22's change to §5.5.
- `Scenarios/README.md`: `terrain`, `leyPoints`, `leyAffinities`, `heights`, `expect.paths`, new event-log lines.
- `docs/smoke-test.md`: camera, a map preset, a line-of-sight check, a ley point bonus, a slope.

---

## Risks & notes

- **PR 0 changes old scripted outcomes only where enemies swapped head-on.** Allies passing through is new behaviour that no existing scenario relies on (none of them blocks an ally on purpose; check `RoundResolverTests`' blocking cases, which use unsided combatants). The back-up pass is the subtle part: keep `CellsMoved`, reaction steps and the reported path consistent, and let the property test find the cases nobody thought of.
- **Old tests will move in PR 2, and that's allowed (M9).** Land the pathfinder behind the open-map fixture first (no combatants in the way: paths must equal the old ones), run the whole suite, and sort the failures into two piles: a mover now going round a standing enemy (expected: update with a comment) and anything else (a tie-break bug: fix the pathfinder). Only then delete `ComputeChebyshevPath`.
- **Client / server drift** is the biggest ongoing risk of this phase: three pure functions (paths, line of sight, and from PR 4 the bonus preview) now live in both languages. Every rule goes into a shared fixture first, and the client never hard-codes a number the server sends (terrain costs, ley power).
- **Playwright and panning.** Playwright scrolls elements into view, but not through a CSS transform. Keep the existing presets at sizes that fit at the default zoom, and give large-map E2E steps an explicit "center on" or "fit" first. A test helper `focusCell(page, x, y)` that centers the camera on a cell will save trouble.
- **Click vs. drag.** Primary-button drag to pan shares the button with planning clicks; the 5 px threshold has to be right on touchpads too. If it isn't, fall back to middle-drag and keys only.
- **Canvas and theme.** The canvas doesn't read CSS; pull the colours from CSS custom properties once (`getComputedStyle`) so the map follows the app's palette, and redraw on a theme change.
- **Spawn placement on GM maps** can put a combatant behind walls from the enemy. The map's `spawns` are the fix; validate them in `MapCatalog`, and have the test suite warn when a preset's sides can't reach each other.
- **`DestinationNear` by path cost** changes where Charge ends only when walls are near; open-map behaviour must stay identical (Chebyshev distance equals path cost there), so the existing Charge scenarios pin it.
- **Pathfinding cost in the AI.** `EnemyAi` evaluates many candidate cells; with Dijkstra per candidate on 60×60 it could add up. Measure in PR 2 with a 60×60 scenario; switch to one distance field per target if it's slow.
- **Line of sight makes existing presets change only where walls exist.** All shipped presets before PR 2 are blank maps, so PR 3 changes nothing in them. Good: keep it that way; new behaviour goes in new map presets.
- **Affinities on shipped profiles and `channeled` on Firebolt and Mend** change behaviour only on maps with ley points, and the old presets have none. Characterization tests stay unchanged; check it.
- **Channeling is a condition nobody stores.** Everything that lists, persists, expires or counts conditions (Redis conditions hash, the AI's "doesn't have it yet" checks, end-of-round expiry, chips) must skip or derive it; the scenarios `ley-downed-no-channeling` and an AI buff check pin it.
- **Movement points vs. cells** (PR 5): any text that says "cells" for movement (`describeAction`, tooltips, `abilities.json` header, the planning help strings) needs a pass. Charge's `BonusIfMoved` deliberately still counts cells.
- **Playback events held during playback** (`GameHubService` `BROADCAST_TIMING`): this phase adds no new broadcasts (the map rides on `EncounterStarted`, results on `ResolutionCompleted`). If one is added, it must go in the table.
