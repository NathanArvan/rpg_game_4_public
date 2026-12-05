# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Current Status

Phase 3A (simultaneous planning → tick-based resolution → GM enemy planning) is **complete and merged**. The old sequential initiative model (`MoveToken` / `DeclareAttack` / `EndTurn`) is gone. **3B.0 Manual Testing Spike** is done: encounters end, monsters can be AI-controlled, and **⚡ Quick Battle** (lobby) lets one user command a party against AI enemies with no setup. Use Quick Battle to try out every change by hand. **3B.1 Combat Profiles** is done: every combatant carries hand-authored combat values (HP, movement range, Speed, melee/ranged accuracy, dodge, damage die) from a preset in `server/src/RpgGame.Api/CombatProfiles/profiles.json`; D&D class dice and Dex are no longer used, and core stats and progression stay deferred until after Phase 3C. **3B.2 Action Points** is done: each round a combatant queues several actions paid from an AP budget (`MaxAp` from its profile; move 1, melee 2, ranged 2, defend 1), all its moves share its movement range, and the round resolves one tick per queue position. **3B.5 Defeat & Incapacitation** is done: at 0 HP a party combatant goes **Downed** and bleeds out after 2 rounds unless an adjacent ally uses **Stabilize** (2 AP); monsters die at 0 HP (`docs/design/DEFEAT_AND_INCAPACITATION.md`; try the **Rescue** Quick Battle). **3B.3 Abilities & Cooldowns** is done (`docs/roadmap/SPRINT_3B3.md`). Abilities are data in `server/src/RpgGame.Api/Abilities/abilities.json` (Power Strike, Cleave, Twin Shot, Mend, Charge, Dash, Firebolt; 3B.6 adds the prepared Brace, Overwatch, Parry and Intercept), listed by id on profiles (Bruiser: Power Strike + Cleave, Brute: Power Strike + Charge, Skirmisher: Mend + Dash + Charge, Scout: Twin Shot + Dash) and battle presets, and copied onto each combatant; they cost their own AP, have ranges and cooldowns, can hit several targets (picked, or found when they resolve), heals net with the tick's damage and can bring a Downed ally back up, and abilities can move their user (Dash: off the movement budget; Charge: runs next to its target and strikes in the same tick, +3 if it ran 2+ cells). The enemy AI heals, cleaves, charges and uses Power Strike. Try the **Abilities** Quick Battle. **3B.4 Conditions** is done (`docs/roadmap/SPRINT_3B4.md`): conditions are data in `server/src/RpgGame.Api/Conditions/conditions.json` (Blessed, Dazzled, Exposed, Emboldened, Fortified, Marked, Flame Ward, Burning, Poisoned, Regenerating, Slowed, Hasted, Rooted, Weakened, Stunned), put on combatants by an ability's `apply_condition` effect (Battle Cry, Stoneskin, Mark, Firebolt → Burning, Envenom → Poisoned, Hamstring → Slowed, Haste, Entangle → Rooted, Sap → Weakened, Shield Bash / Hex → Stunned); they change hit chance (accuracy / dodge) and damage (dealt, and taken by percent or flat, optionally by tag), last N full rounds after the round they land in (shown in words, never as a number), refresh rather than stack, and are cleared by falling. Defend now grants **Guarded** (+3 Dodge) from the start of its tick. Periodic conditions deal or heal damage once at the start of the end of round (before bleedout), and anyone that drops falls then. A profile's `conditionResist` (percent, Brute 25) resists harmful conditions from enemies on a d100. Conditions change the round's movement and AP budgets from the next planning phase (the server sends the effective `movementRange` / `maxAp`), and block actions from the next tick: a Stunned combatant's remaining actions don't happen (reported as blocked, no cooldown) and at planning it's locked in with an empty plan (a round where nobody can act resolves by itself); Rooted stops moves. Try the **Conditions** and **Crowd Control** Quick Battles. **3B.6 Prepared Reactions & Opportunity Attacks** is done (`docs/roadmap/SPRINT_3B6.md`, three PRs). Stepping out of an enemy's melee reach provokes a passive **opportunity attack** (a full weapon hit, rolled and netted at the movement step it happened; a mover it drops stops there), unless the mover uses **Disengage** (`"disengage"`, 2 AP, a move in every other way). Moving into reach or circling doesn't provoke; a combatant moving in the same tick, Stunned, or with `opportunityAttacks: false` on its profile doesn't react; one reaction per combatant per tick. The move highlight hatches cells that would provoke, and the AI Disengages instead of walking out of reach. PR 2: **prepared reactions** are abilities with `"activation": "prepared"` and a `trigger`, targeting `"trigger"` (whoever set it off): queued with no target as the **last** action of a queue, they watch from the start of their tick to the end of the round and fire once, at the movement step hook (**Brace**: an enemy steps into reach, weapon die + 2; **Overwatch**: an enemy moves within 6, a ranged shot); Disengage doesn't avoid them; the cooldown starts when the tick is reached, fired or not; no AP refund, an unused one is reported; a watcher who falls or is Stunned stops watching. The AI ends its queue with a ready one when an enemy could set it off. PR 3: **attack triggers**, checked after the tick's movement and before any attack rolls (targeting `"self"`): **Parry** (`attacked`, melee: `modify_incoming` +4 Dodge against every melee attack on the watcher that tick) and **Intercept** (`ally_attacked`, range 1: `redirect` the first single-target attack by an enemy on an adjacent ally onto the watcher, reach waived; the ability's conditions follow it); a wasted attack triggers nothing; multi-target and `auto` attacks aren't redirected. The AI parries when an enemy is in reach and intercepts for an adjacent ally below half HP with an enemy next to it. Try the **Reactions** Quick Battle. **3M PR 0 (allies pass, no stacking)** is done (`docs/roadmap/SPRINT_3M.md` B1–B5): a mover passes through an ally's cell but can't end there (it backs up along its path to the last cell nobody reached first), enemies block (no head-on swaps; following an enemy that leaves the cell is fine), bodies still block everyone, and each lockstep step is settled as a whole (`RoundResolver.CanEnter`), so plan order can't stack two combatants on one cell; the enemy AI walks through allies too. **3M PR 1 (large maps & camera)** is done: maps up to 60×60 (`RulesConfig.MaxGridSize`; presets' `grid` 5–60), a pan / zoom viewport with a canvas background, precomputed cell highlights and a camera that follows playback; try the **Open Field** Quick Battle (48×32). **3M PR 2 (map files, walls & pathfinding)** is done: hand-written map files (`server/src/RpgGame.Api/Maps/*.json`, a text grid of `.` floor and `#` wall, plus `spawns`) loaded by `MapCatalog`; presets name one with `"map"` and the GM picks one before Start Encounter; the terrain is snapshotted into the encounter (Redis map entry, `Encounter.MapId`, `MapDto`). Every move is a **path** from the shared `Pathfinder` (8 directions, no corner cutting, round walls, standing enemies and bodies, through allies; on an open map it's the old straight path), in the resolver, `PlanValidator`, the enemy AI and the client (`client/src/app/rules/pathfinder.ts`, pinned to the server by `contracts/pathfinding-cases.json`); the budget counts path cells, walls can't be targeted, the move highlight shows reachable cells and hovering one previews the path. Try the **Farmstead** Quick Battle. **3M PR 3 (line of sight)** is done: `LineOfSight.Clear(map, a, b)` (cell centre to cell centre, integer maths, symmetric; a wall blocks when the line crosses its interior; past one wall corner is fine, between two isn't; combatants never block) is checked wherever a range is (attacks incl. melee, heals, conditions, Stabilize, Cleave's targets, opportunity attacks, Brace / Overwatch / Intercept, Charge's run) and a hidden target is wasted as `no_line_of_sight` (planning doesn't check it); the client greys targets out of sight from where the queued moves end and warns about a queued shot (`client/src/app/rules/line-of-sight.ts`, pinned to the server by `contracts/line-of-sight-cases.json`); the AI only targets what it sees, and enemies with a ranged attack ability (Firebolt, Twin Shot) now shoot, stepping out from cover first. Try the **Ruins** Quick Battle. Execution order is 3B.0 → 3B.1 → 3B.2 → 3B.5 → 3B.3 → 3B.4 → 3B.6 (prepared reactions & opportunity attacks) → **3M (maps & terrain: large maps + pan/zoom, walls & buildings, ley points (3M.5, after 3M.2), terrain types, elevation)** → 3C. See `docs/roadmap/ROADMAP_STRATEGIC.md`.

## Documentation

### Design
- `docs/design/GAME_DESIGN.md` — Core rules & design philosophy; tactics-first, setting-agnostic system. Start here for any design question.
- `docs/design/DESIGN_SPIKE.md` — Locked decisions for Phase 3A: conflict resolution model, mutual kills, HP netting, damage pipeline, placeholder stats.
- `docs/design/TICK_RESOLUTION.md` — Tick-based resolution loop, path-based movement, action queue schema, opportunity attacks. Supersedes the single-pass phase model in DESIGN_SPIKE.
- `docs/design/DEFEAT_AND_INCAPACITATION.md` — Slice 3B.5 locked decisions: bleedout at 0 HP (Downed → Stabilize or die after 2 rounds; monsters die at 0 HP by default). Bleedout length and finishing blows to be revisited with character stats.
- `docs/design/ELEVATION.md` — Slice 3M.4 draft (not locked): integer height levels, slopes/cliffs derived from height difference, high-ground hit/range bonuses, line of sight over terrain.
- `docs/design/ABILITIES.md` — Slice 3B.3 locked decisions: abilities as data (targeting + effects that each resolve in a fixed phase), healing netted with damage, cooldowns, teams in the engine, and how spells, conditions, AoE, reactions and perception fit later.
- `docs/design/LEY_LINES.md` — Slice 3M.5 locked decisions: ley points and resonance merged into one concept (ley points shaped as points, areas, lines or the whole map, with a power and an optional aspect; opposed aspects decide overlaps); each combat profile's ley affinities (several allowed) decide what Channeling does for it (damage, accuracy, cooldowns, healing, …), applied as one derived condition. Ley lines (linked ley points) and ley points that harm come in 3D.4. Supersedes the ley point / resonance parts of MAGIC_SYSTEM.md.
- `docs/design/MAGIC_SYSTEM.md` — The original environmental magic design (its ley point and resonance sections are superseded by LEY_LINES.md); defers internal character magic sources to post-playtesting.

### Workflow & Testing
- `docs/DEVELOPMENT_WORKFLOW.md` — Local dev guidance; which services to run in containers vs on the host.
- `docs/smoke-test.md` — Automated E2E (Playwright) + manual two-browser smoke test for the current planning/resolution loop.
- `docs/CODE_QUALITY.md` — Historical refactoring checklist (all items done; kept for context).
- `docs/TESTING_ROADMAP.md` — Test-suite improvements, all done: multi-round scenarios, event log, real-Redis and hub integration tests, client test-data builders, shared client/server plan-validation cases, seeded dice for E2E, a `game-hub.service` spec.

### Roadmap
- `docs/roadmap/ROADMAP_STRATEGIC.md` — High-level plan: what to build, in what order, data contracts per slice.
- `docs/roadmap/SPRINT_3M.md` — Sprint doc for Phase 3M Maps & Terrain (in progress: PRs 0–3 done): a PR 0 movement fix (allies pass through each other, no stacking) then all five slices in six PRs (large maps & camera → map files, walls & pathfinding → line of sight → ley points → terrain types → elevation), decisions B1–B5 and M1–M24 (all locked; M15–M19 from the ley points spike, 2026-12-05), order of work, contracts, tests.
- `docs/roadmap/SPRINT_3B6.md` — Sprint doc for 3B.6 Prepared Reactions & Opportunity Attacks (complete): decisions X1–X16, PR plan, contracts, tests, and what changed in each PR.
- `docs/roadmap/SPRINT_3B4.md` — Sprint doc for 3B.4 Conditions & Status Effects (complete): decisions C1–C14, PR plan, contracts, tests, and what changed in each PR.
- `docs/roadmap/SPRINT_3B3.md` — Sprint doc for 3B.3 Abilities & Cooldowns (complete): PR plan, contracts, tests, and what changed in each PR.
- `docs/roadmap/SPRINT_3A.md` — Detailed sprint doc for Phase 3A (complete; reference for how slices are specified).

## Commands

### Full Stack (Docker — local dev)
```bash
docker compose up --build        # Start all services (applies docker-compose.override.yml dev settings)
docker compose up                # Start without rebuilding
docker compose down              # Stop all services
```

### Production (Docker Compose)
```bash
# Runs on the DigitalOcean droplet at /opt/rpg/
docker compose -f docker-compose.prod.yml up -d   # Start/update
docker image prune -f                              # Clean old images
```
Images are pulled from GHCR (`ghcr.io/nathanarvan/rpg-api:latest`, `ghcr.io/nathanarvan/rpg-client:latest`).
Copy `.env.example` → `.env` and fill in secrets before first run.

### Client (Angular 19)
```bash
cd client
npm ci --legacy-peer-deps        # Install deps (required flag for NGXS peer dep mismatch)
npm start                        # Dev server on http://localhost:4200 (proxies /api + /hubs to http://localhost:5291)
npm run build                    # Production build → dist/client/browser/
npm test -- --watch=false --browsers=FirefoxHeadless   # Karma/Jasmine unit tests (only Firefox launcher is installed)
npm run contracts:hub            # Regenerate hub-contracts.generated.ts from C# records
```

**Angular code generation:** Always use the Angular CLI (`ng generate`) to scaffold new Angular artifacts — components, services, interceptors, guards, pipes, directives, state classes, etc. Do not write these files by hand. Run `ng generate` from the `client/` directory (e.g., `npx ng generate component foo/bar`).

**Component files:** All components must use separate template and style files (`templateUrl` + `styleUrl`). Never use inline `template:` or `styles:` in the `@Component` decorator.

### Server (.NET 10)
```bash
cd server
dotnet build
dotnet watch --project src/RpgGame.Api   # Host API on http://localhost:5291 with hot reload
dotnet test                              # all xUnit tests: Rules, Api unit tests and Api integration tests (needs Docker)
dotnet test tests/RpgGame.Rules.Tests    # rules engine + scenarios only (no DB/Redis, ~1s)
dotnet test tests/RpgGame.Api.Tests      # Api unit tests (mocked Redis, EF InMemory, ~8s)
dotnet test tests/RpgGame.Api.IntegrationTests  # real Redis + hub via Testcontainers (needs Docker, ~30s)

# EF migrations (from server/src/RpgGame.Infrastructure/)
dotnet ef migrations add <Name> --startup-project ../RpgGame.Api
dotnet ef database update --startup-project ../RpgGame.Api

# Regenerate OpenAPI spec (requires swashbuckle CLI, installed as dotnet tool)
dotnet swagger tofile --output ../contracts/openapi.json src/RpgGame.Api/bin/Debug/net10.0/RpgGame.Api.dll v1
```
Note: `dotnet build` of the API also rewrites `contracts/openapi.json` via a post-build step.

### Design Loop (game-rule changes)
Combat rules live in the pure `RpgGame.Rules` library, so a rule change doesn't need the server, a browser or containers:
1. Change the rule in `server/src/RpgGame.Rules/` (usually `RoundResolver`, `CombatProfile` or `RulesConfig`). To retune a profile instead, edit `server/src/RpgGame.Api/CombatProfiles/profiles.json`.
2. Add or adjust a scenario JSON in `server/tests/RpgGame.Rules.Tests/Scenarios/` (format: that folder's `README.md`; `"ai"` plans run the enemy AI; `"rounds"` plays several rounds in a row; abilities come from the shared `Scenarios/library/abilities.json` and conditions from `Scenarios/library/conditions.json` unless the scenario defines its own; `expect.events` checks lines of the event log, which a failing scenario prints; `"terrain"` rows put walls on the map and `expect.paths` pins the cells a mover walked, 3M.2) and/or a `RoundResolverTests` / `EnemyAiTests` case.
3. `dotnet test server/tests/RpgGame.Rules.Tests` — runs in about a second.
4. Then the full `dotnet test` (the `ResolutionServiceTests` characterization tests pin exact feed text and persistence; the integration tests play whole rounds over the hub with real Redis/Postgres) and E2E if the change reaches the client.

### End-to-End Tests (Playwright)
```bash
docker compose up -d --build     # or run API + client on the host; anything serving the app on :4200 (the API needs Dice__Seed=1 for seeded-dice.spec.ts)
cd e2e
npm ci
npx playwright install chromium  # first time only
npm test                         # E2E_BASE_URL overrides the default http://localhost:4200
```
Specs: `quick-battle.spec.ts` (one browser: play the Training Dummy preset to victory; plan three Skirmish heroes and Lock In All; Farmstead's walls and path preview (3M.2); Ruins' greyed target and "no line of sight" (3M PR 3); Open Field's camera: on a big map use the `fitMap` / `centerOnSelected` helpers before clicking far cells, since Playwright doesn't scroll through the camera's transform) is the fastest end-to-end check and the default smoke test for each slice. `combat-loop.spec.ts` drives two isolated browser contexts (GM + player) through register → campaign → session → join → add monster → start encounter → plan → lock in → resolution on both screens, with manual GM planning. `enemy-ai.spec.ts` checks an AI monster resolves a round with no GM input. `seeded-dice.spec.ts` asserts exact outcomes (HP numbers, feed lines): the API must run with `Dice:Seed=1`, which `docker-compose.override.yml` and `docker-compose.e2e.yml` (CI) set. Run it after any change that crosses the client/server boundary (hub methods, contracts, NGXS handlers, templates).

## Architecture

### Layers (Server)
Clean Architecture with four projects:
- **RpgGame.Domain** — Entities only (no EF, no Identity). All game entities live here.
- **RpgGame.Infrastructure** — EF `AppDbContext` (IdentityDbContext<AppUser>), `AppUser`, migrations. Depends on Domain.
- **RpgGame.Rules** — Pure combat rules engine. **No dependencies at all** (no packages, no EF/Redis/SignalR/ASP.NET/logging, no Domain). Maps & paths (3M.2, `Map.cs`, `Pathfinder.cs`): `BattleMap` (size + terrain rows, `.` floor / `#` wall; `Open(w, h)`, `Parse(rows)` (errors name row and column), `InBounds` / `IsWall` / `IsPassable`; `TerrainType.All` = floor, wall) is `EncounterState.Map` (`GridWidth` / `GridHeight` forward to it; `new EncounterState(w, h, …)` builds a blank map); `Pathfinder.Path(map, from, to, obstacles?)` (null when unreachable), `Cost`, `PathToward` (the reachable cell closest to the target when combatants wall it off; never ends a detour on an ally), `Reachable(map, from, budget, obstacles?)`, `DistanceField`, `StepCost` (1 until PR 5), `CanStep` (no corner cutting); `PathObstacles(Blocked, NoEnd)` / `PathObstacles.For(mover, others)` (standing enemies and bodies blocked, allies passable). The resolver routes every move (plain, Disengage, ability) with `RoutePath` from where everyone stands at the start of the tick (null map path → stays put; walled off by combatants → `MovementOutcome` blocked by the first of them on the map path), `DestinationNear(from, target, reach, map, isFree, obstacles)` picks Charge's cell by path cost; `PlanValidator.Validate(…, BattleMap map, …)` measures moves along map paths and rejects walls and walled-off cells ("Can't reach (x, y) from here."; an `(int w, int h)` overload builds a blank map); `EnemyAi` walks by path, targets the nearest enemy by path cost and ignores ones the map walls off. Line of sight (3M PR 3, `LineOfSight.cs`): `LineOfSight.Clear(map, a, b)` (doubled integer coordinates; a cell that `BattleMap.BlocksSight` (walls) blocks when the centre-to-centre segment crosses its interior; at a grid corner the two touching cells block only together; end cells never block; symmetric); `RoundContext.CanSee` is part of `CheckAttackTarget` / `CheckHealTarget` / `CheckConditionTarget`, Stabilize and `FindAutoTargets` (→ `WastedReason.NoLineOfSight`), opportunity attacks (reactor → the cell the mover leaves), movement triggers (watcher → the mover's new cell), Intercept (watcher → ally) and Charge's run (checked at the start, like range); `EnemyAi` needs sight for every reach / range check, and a combatant with a ranged attack ability (active, chosen enemy targets, no move, ranged attacks only) is a shooter: out of reach it shoots what it sees, else walks to the nearest cell that sees its target (`ChooseShootingSpot`) and shoots. Own immutable types (`EncounterState`, `CombatantState`, `CombatProfile`, `PlannedAction`, `RoundOutcome`, …), `CombatProfile` (per-combatant values: MaxHp, MovementRange (cells per round, shared by all moves), Speed, Melee/RangedAccuracy, Dodge, BaseDamage die, MaxAp; an attack hits when d20 + the attacker's accuracy ≥ the target's Dodge), `RulesConfig` (shared constants: `MeleeReach`, the AP cost of each action type (Disengage 2), `BleedoutRounds`), `CombatantStatus` (Standing / Downed / Stable / Dead, 3B.5; `CombatantState.IsDefeated` = not standing, plus `BleedoutRoundsLeft`; `CombatProfile.CanBeDowned`), abilities (3B.3, `Abilities.cs`: `AbilityDefinition` = AP cost, cooldown, tags, `Targeting` (kind, filter, range) and an ordered list of `AbilityEffect`s (`AttackEffect` with a `DamageSpec`: weapon die or a fixed die, + bonus, × multiplier; `HealEffect`: die + bonus, `CanRevive`; `MoveEffect`: to a planned cell or next to the target, `MaxCells`, `UsesMovementBudget`, resolved with the tick's moves; `DamageSpec.BonusIfMoved` for Charge; an ability that moves checks its range when the move starts and its melee attack needs reach after it; `RoundResolver.DestinationNear` picks where a move to a target ends); target kinds `Combatant` (one chosen), `Self`, `Combatants` (up to `Count` chosen, `PlannedAction.TargetCombatantIds`) and `Auto` (every standing match within range after the tick's movement, nearest first); `CombatProfile.Abilities` is the loadout; `CombatantState.Team` and `Cooldowns`; `Relations.Between` is the only place that decides ally vs enemy; conditions (3B.4, `Conditions.cs`: `ConditionDefinition` = id, name, `Harmful`, tags, `Modifiers` (accuracy, dodge, `AttackKind` filter, damage dealt, `DamageTakenModifier` (percent, flat, tags), and — acted on from 3B.4 PR 2/3 — movement, AP, `PeriodicEffect`, `Blocks`); `ActiveCondition` (definition, `RoundsLeft` = full rounds after the current one, source); `CombatantState.Conditions`; budgets and blocks (3B.4 PR 3): `ConditionMath.EffectiveMovementRange` / `EffectiveMaxAp` / `EffectiveProfile` from the conditions at the start of the round (the resolver's movement budget and AP cut use them for the whole round), `BlockingCondition` / `IsBlocked` (`BlockKind.All` = Stunned: checked at the start of each tick, the action is reported in `TickOutcome.Blocked` (`BlockedAction`) and an ability isn't used; `BlockKind.Move` = Rooted: plain moves blocked and reported, an ability's move just doesn't happen) and `CannotAct` (Stunned or 0 AP: skips the round at planning); opportunity attacks (3B.6 PR 1: after each lockstep movement step, `ResolveStepReactions` finds every enemy whose melee reach the step left (mover not disengaging; reactor standing, not Stunned, `CombatProfile.OpportunityAttacks`, not moving itself this tick, one passive reaction per tick, `RoundContext.PassiveUsedThisTick`), rolls them (movers in plan order, reactors in combatant order; weapon die, source tags `melee` + `opportunity`), nets the step's batch and runs `ResolveFalls`; a fallen mover stops (`MovementOutcome.StopReason` = `Fell`); reported in `TickOutcome.Reactions` (`ReactionOutcome`: reactor, trigger, `ReactionKind`, step from 1, the `AttackOutcome`); `ActionType.Disengage` is a move that provokes none, `MoveEffect.Disengage` for ability moves); prepared reactions (3B.6 PR 2: `AbilityActivation.Prepared` + `AbilityDefinition.Trigger` (`ReactionTrigger(TriggerKind, Range?, AttackKind?)`; `TriggerKind` `EnemyEntersReach` / `EnemyMovesWithin`, `Attacked` / `AllyAttacked`), `TargetKind.Trigger`; at its tick a prepared ability goes into `RoundContext.Watching` (reported in `TickOutcome.Watching`, `PreparedReaction`; cooldown starts) instead of resolving; `ResolveStepReactions` also checks every watcher's movement trigger and resolves its attack effects on the mover in the same batch (a reactor's opportunity attack first), then it stops watching; falling (`SetStatus`) or a Stunned check at the start of each tick ends watching; still watching at the end → `RoundOutcome.UnusedReactions`; PR 3: `ResolveAttackPhase` collects every attack and heal of the tick (with its reach check) before rolling, and `ResolveAttackTriggers` runs on that list: `AllyAttacked` watchers with a `RedirectEffect` (Intercept) retarget the first non-wasted single-target attack by an enemy on an ally in range (`AttackOutcome.InterceptedFromId`; an ability's `TickTargets` follow it), then `Attacked` watchers with a `ModifyIncomingEffect` (Parry) add its Dodge to every matching attack on them (`AttackRoll.ReactionDodge`); both reported in `TickOutcome.Reactions` with step 0, no attack, and `ReactionOutcome.InterceptedFromId` / `ReactionDodge`); `CombatProfile.ConditionResist` (percent: a harmful condition from an enemy is resisted on a d100 ≤ it, rolled in the Effects phase only when it's above 0, reported as `Resisted`); `ApplyConditionEffect` (condition copy, duration, `RequiresHit`) resolves in the Effects phase on the targets the ability found in the Attack phase, so it counts from the next tick; Defend grants `RulesConfig.GuardedCondition` (+3 Dodge) at the start of its tick; `ConditionMath` is the only place that works out what conditions do (summed modifiers, damage taken: flat then percent, floored, min 0; finishing blows ignore conditions); the same condition refreshes to the longer duration; falling clears conditions and none land on someone down; end of round: periodic effects first (every standing combatant's `PeriodicEffect`s, combatant order then application order, damage through its own damage taken with the condition's tags, netted per combatant, capped at max HP), then the same 0-HP check as a tick (`ResolveFalls`: an end-of-round fall is in `DefeatedThisRound` and doesn't bleed that round), then bleedout, cooldowns, and conditions at 0 expire while the rest count down; `TickOutcome.Conditions` (`ConditionOutcome`: applied / refreshed / resisted / wasted), `RoundOutcome.PeriodicEffects` (`PeriodicOutcome`), `RoundOutcome.ExpiredConditions`, `AttackRoll.ConditionAccuracy` / `ConditionDodge`, `AttackOutcome.ConditionDamage`); `ActionType.Ability` + `PlannedAction.AbilityId`; one reach check, `CheckAttackTarget`, where line of sight and vision will go), `PlanValidator` (a queue's AP total and movement budget (Disengage counts as a move), a prepared ability takes no target and must be last (`PlanValidator.PreparedNotLast`) — both changed by the optional `conditions` — rejecting any plan while Stunned and moves / moving abilities while Rooted, plus abilities: in the loadout, off cooldown, once per round if it has a cooldown, the right target shape, Dash within its cells, Charge estimated from `positions` and counted toward the budget; used by `PlanningService` and the resolver), `IDiceRoller` (`RandomDice`, `SeededDice`, `ScriptedDice`), `RoundResolver.Resolve(state, plans, dice, config)` — the tick loop; its `RoundOutcome` also reports each attack's `AttackRoll` (d20, accuracy, target dodge), the `ResolvedPlans` (queues cut to their AP) and the end-of-round bleedout (`EndOfRound`). At 0 HP a combatant goes Downed (if `CanBeDowned`) or dies, HP stops at 0; Stabilize resolves in the Effects phase; a hit on someone already down at the start of the round finishes them off; an ability is used (and starts its cooldown) once its tick is reached, its attacks and heals share the tick's netting batch (HP capped at max after netting; a heal on someone Downed or Stable gets them back up unless a finishing blow lands in the same tick, and they don't act again until next round), and cooldowns tick down at the end of the round (`TickOutcome.AbilityUses` / `Heals`, `RoundOutcome.RevivedThisRound`, `Next` carries the new cooldowns) — and `EnemyAi.PlanRound(state, teamById, aiIds, config)`, the simple enemy AI, which returns an AP queue per AI combatant (first a ready heal on an ally in range who is Downed or below half HP; then a ready condition ability (3B.4): a buff that someone it would reach doesn't have yet, or a debuff its target doesn't have yet; it plans within its effective AP and movement, isn't planned while it can't act, and doesn't walk or charge while Rooted; then melee an adjacent enemy as often as AP allows (3B.6 PR 2: any queue that ends on a lone Defend or leftover AP gets a ready prepared reaction instead when its trigger could happen this round — Brace if a standing enemy could walk into its reach, Overwatch if one could move within its range, Parry if a standing enemy is in reach, Intercept if an ally in range is below half HP with an enemy next to it; 3B.6: a walk that would leave a standing enemy's reach becomes a Disengage if AP allows, else it fights the adjacent enemy; a Charge that would provoke isn't used), opening with a ready multi-target ability if it would hit 2+ enemies or else a ready melee attack ability, else Charge it if a ready Charge reaches it, else walk toward the nearest one, avoiding other AI walkers' paths, and attack with the AP left if the walk ends next to it). Never mutates inputs; plan (dictionary) order is meaningful (roll order, result order, contested-cell winner); the Api passes plans in combatant creation order. Auto targets tie on distance in the state's combatant order.
- **RpgGame.Api** — Controllers, SignalR Hubs, services, `Program.cs`. Depends on Domain, Infrastructure and Rules (never the reverse).

`AppUser` intentionally lives in Infrastructure (not Domain) because it extends `IdentityUser`.

### Domain Entities
- **Campaign** — Id, Name, CreatedAt; relations: Members[], Sessions[]
- **CampaignMember** — CampaignId, UserId, Role (Gm|Player); unique index on (CampaignId, UserId)
- **GameSession** — Id, CampaignId, JoinCode (6-char alphanumeric, unique), StartedAt
- **Character** — Id, UserId, Name, CombatProfile (preset id, default `skirmisher`), Race, Class, Level, BaseStats (JSONB: Str/Dex/Con/Int/Wis/Cha), MaxHp, CurrentHp (the D&D-style fields are unused by combat since 3B.1; removal deferred to the stats/progression decision)
- **Encounter** — Id, GameSessionId, Status (Active|Ended), StartedAt, EndedAt (nullable), RoundNumber, MapId (nullable: the map file it's fought on, 3M.2; the terrain itself is snapshotted in Redis); unique-active index on GameSessionId
- **EncounterCombatant** — Id, EncounterId, UserId, CharacterId (nullable — null for monsters), CharacterName, CombatantType (`player` | `monster`), IsAiControlled, SortOrder (creation order: players then staged monsters, a preset's order, mid-fight monsters last; combatants are always loaded in this order, so AI planning order, roll order and tiebreaks repeat from run to run instead of following random ids), Profile (JSONB `CombatProfileValues`: the combat profile copied in when the combatant was created, with any battle-preset overrides applied, incl. an optional `CanBeDowned`, the ability loadout `Abilities` (full `AbilityValues` copies, 3B.3) `ConditionResist` (3B.4; null = 0) and `OpportunityAttacks` (3B.6; null = true, stored only when false); null only on pre-3B.1 rows, read as the default profile)
- **GameEvent** — Id, EncounterId, OccurredAt, EventType (string), Payload (JSONB); append-only log

### API Routing Convention

All REST controllers use the `api/` prefix directly in their `[Route]` attribute (e.g. `[Route("api/auth")]`). This means the URL `/api/auth/register` is the actual route on the server — no path rewriting anywhere. The nginx proxy and the Angular dev proxy both forward `/api/` to the API without stripping the prefix. **Never use `[Route("auth")]` without the `api/` prefix — it will work in Docker (where nginx historically rewrote paths) but break the Angular dev proxy and any direct curl/Swagger calls.**

### API Endpoints

| Method | Route | Description |
|--------|-------|-------------|
| POST | `/api/auth/register` | Register user, returns JWT |
| POST | `/api/auth/token` | Login, returns JWT |
| POST | `/api/campaigns` | Create campaign (GM becomes first member) |
| POST | `/api/campaigns/{id}/sessions` | Start session → returns `{ joinCode, gameSessionId }` |
| POST | `/api/characters` | Create character |
| GET | `/api/characters/mine` | List caller's characters |
| GET | `/api/characters/{id}` | Get character |
| PUT | `/api/characters/{id}` | Update character |
| DELETE | `/api/characters/{id}` | Delete character |
| GET | `/api/combat-profiles` | Combat profile presets (`CombatProfileDto[]`) for the character and monster pickers |
| GET | `/api/maps` | Map files (`MapSummaryDto[]`: id, name, description, width, height) for the GM's map picker (3M.2) |

### Auth Flow
1. Client POSTs to `/api/auth/register` or `/api/auth/token` → receives JWT
2. JWT stored in `sessionStorage` by `AuthService`
3. HTTP `AuthInterceptor` adds `Authorization: Bearer {token}` to all requests
4. SignalR connection passes JWT via `accessTokenFactory` → query string `?access_token=<token>`
5. `Program.cs` JwtBearer `OnMessageReceived` reads from query string

### Quick Battle (3B.0)
One click from the lobby: `StartQuickBattle(presetId)` creates a campaign (caller is GM), a session and an encounter from a **battle preset**, joins the caller to the session group and opens round 1. The caller controls every party combatant (`CombatantType "player"`, no `Character` row); enemies are AI-controlled monsters. The planning timer is off (`PlanningTimerEnabled = false` → `PlanningTimerDurationSeconds = 0`). The client shows the player view (`SessionState.quickBattlePresetId` set, `isGm` false) plus a Quick Battle panel (Force Resolve / Restart / Leave); the result overlay offers Play again.
- **Presets:** `server/src/RpgGame.Api/QuickBattle/Presets/*.json` (copied to the output folder): Skirmish, Ambush, Training Dummy, Rescue, Abilities, Conditions, Crowd Control, Open Field (3M.1: 48×32, `"grid": [48, 32]`; `grid` must be 5–60 on each side), Farmstead (3M.2: `"map": "farmstead"`, a map file whose size and walls replace `grid`; every `at` must be floor), Ruins (3M PR 3: `"map": "ruins"`, a colonnade and pillars; goblin archers with Twin Shot; the E2E Lookout behind the pillar at (14,13)), Reactions (3B.6: Brace on the Bruiser and the Brute, Overwatch on the Scout and a Goblin Archer, Intercept on the Bruiser, Parry on the Skirmisher and the Brute). Each lists combatants with `name`, `side` (`party` | `enemy`), `profile` (a combat profile id), `at` [x, y], optional `ai` (enemies default to true), and optional overrides of single profile values: `hp`, `damage` (die), `speed`, `move`, `meleeAccuracy`, `rangedAccuracy`, `dodge`, `ap`, `conditionResist` (3B.4), `opportunityAttacks` (3B.6; the Training Dummy's dummy has `false`), `downs` (goes Downed at 0 HP; default by side: party yes, enemies no), `abilities` (ability ids replacing the profile's loadout, 3B.3), `startHp` (HP at the start, default max HP, e.g. to start someone hurt). `BattlePresetCatalog` validates them at startup and stops the API with the file name if one is broken. To add a battle, drop in a new file; `order` sets its place in the menu (lowest first = default).
- **Stats:** the resolved profile (preset + overrides) is stored on `EncounterCombatant.Profile`, like every other combatant. Live HP is keyed by combatant ID when there's no character.
- **Several characters per user:** `PlanAction` takes the `combatantId` of one of your `player` combatants (required if you control more than one). `LockIn` locks all your living combatants; unplanned ones defend (at least one must have a plan). The client tracks plans per combatant and which one you're planning for (click your token or tracker row); the button reads "Lock In All (n/m planned)".

### Combat Loop (Phase 3A)
1. **Lobby** — GM creates campaign → starts session → connects; GM can `AddMonster` with a combat profile (staged in Redis until the encounter starts). Players join with a character.
2. **StartEncounter** — creates Encounter + Combatants (each gets a copy of its combat profile: the character's, or the staged monster's; everyone starts at the profile's MaxHp), places players on row 0 and monsters on row 19, broadcasts `EncounterStarted` + `PlanningPhaseStarted`, starts the planning timer (`GameConstants.PlanningTimerSeconds`, currently 300s).
3. **Planning** — each player queues actions (`move` | `disengage` (3B.6, 2 AP) | `melee_attack` | `ranged_attack` | `defend` | `stabilize` (a downed ally, 3B.5) | `ability` (`abilityId` + target, 3B.3)) as a `PlannedActionArray` whose total AP cost fits the combatant's `MaxAp` (3B.2; basic costs arrive in `PlanningPhaseStarted.apCosts`, abilities carry their own `apCost` in each combatant's `abilities`, with its `cooldowns`), and locks in. Each `PlanAction` replaces the whole queue; an empty queue clears it. AI-controlled monsters are planned and locked in by the server as soon as the phase opens (`AiPlanningService` → `EnemyAi`). The GM plans the other monsters (`PlanEnemyAction`, which can also override an AI monster for one round) and locks in all enemies at once (`LockInEnemies`; unplanned manual monsters defend). If every monster is AI, the round resolves when the last player locks in.
4. **Resolution** — when every living combatant is locked in (or GM `ForceResolve`, or timer expiry), `ResolutionService` hands state to `RoundResolver`, which runs the tick loop (one tick per queue position; Movement → Attacks → Effects within each); `ResolutionService` then writes Redis + `GameEvent`s, and `RoundOrchestrator` broadcasts `ResolutionCompleted` (which carries `defeatedCombatantIds`, `revivedCombatantIds` (healed back up, 3B.3), each attack's `roll` and `wastedReason`, each tick's `heals`, `conditions` and `blocked` actions (3B.4 PR 3), each tick's `reactions` (3B.6: opportunity attacks and prepared reactions, with their step and attack) and `watching` (prepared reactions starting to watch, with their feed line) and each move's `stopReason` / `disengaging`, the end of round's `periodic` effects (3B.4), `endOfRound` bleedout, `expiredConditions` and `unusedReactions` (3B.6 PR 2), and the resolved `queues` with each action's AP cost; abilities carry `activation` / `trigger` (with a `description`); a roll's `reactionDodge` (Parry) and an attack's `interceptedFromId` (Intercept), 3B.6 PR 3) plus one `CombatantDefeated` per newly defeated combatant.
5. **Next round or end** — after a playback delay (3s per tick), `RoundOrchestrator` checks `EncounterEndCheck`: if one side has no standing combatants (downed and stable count as out) (and both sides had at least one), `EncounterService.EndEncounterAsync` marks the encounter `Ended`, logs an `encounter_ended` GameEvent and deletes the session's Redis encounter state, and `EncounterEnded` (`winningSide`: `party` | `enemy` | `draw`) is broadcast. Otherwise the next `PlanningPhaseStarted` is sent and the timer restarts. Clients show a result overlay; "Return to lobby" clears encounter state, and the GM can start a new encounter in the same session.

### Real-Time (SignalR + Redis)
- Hub at `/hubs/game`, requires `[Authorize]`
- Redis serves dual purpose: SignalR backplane AND live state
- Group naming: `session:{sessionId}` (UUID, not the join code)
- Method/event names are constants in `Contracts/Hub/HubEvents.cs` (mirrored in the generated TS contracts)

**Hub methods (client → server):**

| Method | Auth | Description |
|--------|------|-------------|
| `JoinSession(joinCode, displayName, characterId?)` | Any | Validates join code, adds to Redis, broadcasts `PlayerPresenceChanged` |
| `AddMonster(joinCode, monsterName, isAiControlled, profileId)` | GM only | `profileId` null → default `grunt`, unknown → `ActionRejected`. Stages a monster pre-encounter (or spawns one mid-encounter; an AI one plans and locks in immediately); broadcasts `MonsterAdded` |
| `StartEncounter(joinCode, mapId)` | GM only | Creates encounter + combatants on the map file `mapId` (null → blank 20×20; unknown → `ActionRejected`), placing players on its party spawns and monsters on its enemy spawns (then the nearest free floor cells, `SpawnPlacement`), seeds map/HP, starts round 1 planning |
| `PlanAction(joinCode, plannedAction, combatantId)` | Player (own combatant) | Validates (targets, AP budget, shared movement budget, abilities: loadout, cooldown, target side) and stores the action queue for one of the caller's characters, replacing the previous one; an empty queue clears it (`combatantId` may be null if they control only one) |
| `LockIn(joinCode)` | Player | Locks in all the caller's living characters (unplanned → defend); one `PlayerLockedIn` each; triggers resolution if everyone is locked in |
| `GetQuickBattlePresets()` | Any | Returns `QuickBattlePresetDto[]` (id, name, description) |
| `StartQuickBattle(presetId)` | Any | Creates campaign + session + encounter from a preset, joins the caller, opens round 1; returns `QuickBattleStartedResult` (joinCode, campaignId, gameSessionId, presetId) |
| `PlanEnemyAction(joinCode, combatantId, plannedAction)` | GM only | Stores (or, if empty, clears) the action queue for one monster |
| `LockInEnemies(joinCode)` | GM only | Locks in all living monsters (unplanned → defend) |
| `ForceResolve(joinCode)` | GM only | Resolves immediately; unplanned combatants defend |

**Server → client broadcasts:**
`PlayerPresenceChanged`, `MonsterAdded`, `EncounterStarted`, `PlanningPhaseStarted`, `PlayerLockedIn`, `AllLockedIn`, `ResolutionCompleted`, `CombatantDefeated`, `EncounterEnded`, `ActionRejected`

**Redis key patterns:**

| Key | Type | Contents |
|-----|------|----------|
| `session:{sessionId}:players` | Hash | Connected player presences |
| `session:{sessionId}:pending_monsters` | List | Monsters staged before the encounter starts, as JSON `{ name, isAiControlled, profile }` (plain-name entries read as manual; no `profile` → default enemy profile) |
| `session:{sessionId}:active_encounter` | JSON | `encounterId`, `roundPhase`, `roundNumber`, `planningTimerExpiresAt`, combatants[] (`id`, `userId`, `combatantType`, `isAiControlled`) |
| `encounter:map:{encounterId}` | JSON | grid dims, positions by combatantId, `mapId` and `terrain` (rows; 3M.2, snapshotted from the map file at the start; null = blank) |
| `character:live:{id}` | Hash | `currentHp`, `profile` (profile id; the values live on the combatant row) — keyed by character ID for players, combatant ID for monsters |
| `encounter:{encounterId}:planned_actions` | Hash | combatantId → `PlannedActionArray` JSON |
| `encounter:{encounterId}:locked_in` | Set | Locked-in combatant IDs |
| `encounter:{encounterId}:defeated` | Set | Combatant IDs out of the fight (downed, stable or dead). A heal that revives someone removes them (and their `status` entry) via `ReviveAsync` |
| `encounter:{encounterId}:cooldowns` | Hash | combatantId → JSON `{ abilityId: roundsLeft }` (3B.3); no entry = nothing on cooldown |
| `encounter:{encounterId}:conditions` | Hash | combatantId → JSON list of `{ condition: <definition copy>, roundsLeft, sourceId }` (3B.4), in the order applied; no entry = none |
| `encounter:{encounterId}:status` | Hash | combatantId → `downed:2` / `stable:0` / `dead:0` (status:bleedout rounds left, 3B.5). Defeated with no entry = dead |

### Client State (NGXS)
Five state slices, all registered in `app.config.ts`. Redux DevTools + Logger plugins enabled.

| Slice | Key fields |
|-------|-----------|
| `SessionState` (`state/session/`) | `campaignId`, `gameSessionId`, `joinCode`, `isGm`, `status`, `connectedPlayers[]`, `quickBattlePresetId` |
| `CharacterState` (`state/character/`) | `characters[]`, `selected`, `loading` |
| `EncounterState` (`state/encounter/`) | `encounterId`, `active`, `roundPhase`, `roundNumber`, `combatants[]` (with `movementRange`, `maxAp`, `abilities`, `cooldowns`, `conditions`), `armedAbilityId` (the ability the next grid click uses), `myPlannedActions` (queue per combatant), `selectedCombatantId`, `lockedInCombatantNames`, `planningTimerExpiresAt`, `resolutionTicks`, `gmSelectedEnemyId`, `enemyPlannedActions` (queue per monster), `apCosts` |
| `MapState` (`state/map/`) | `gridWidth/Height` (20×20 by default, up to 60×60 from the encounter), `positions` (Record<combatantId, {x,y}>), `mapId`, `mapName`, `terrain` (rows; empty for an all-floor map), `terrainTypes`, `leyPoints`, `heights` (3M.2, from `MapDto`) |
| `FeedState` (`state/feed/`) | `entries[]`, `unreadCount` |

### Client Services (`core/services/`)
- **AuthService** — register, login, getToken, getUserId (parses JWT), isLoggedIn, logout
- **CampaignService** — createCampaign, startSession
- **CharacterService** — getMyCharacters, createCharacter, updateCharacter, deleteCharacter
- **GameHubService** — SignalR connection; invokes all hub methods; dispatches NGXS actions on received events. Hands `ResolutionCompleted` to `ResolutionPlaybackService`, and holds the encounter events that arrive mid-playback (`PlanningPhaseStarted`, `PlayerLockedIn`, `AllLockedIn`, `CombatantDefeated`, `EncounterEnded`, `MonsterAdded`) until playback ends. Which broadcasts wait is declared in `BROADCAST_TIMING` (a `Record` over every hub event, so a new broadcast won't compile until it's listed; `game-hub.service.spec.ts` pins the table and the holding behaviour). The connection comes from the `HUB_CONNECTION_FACTORY` token (specs pass a fake)
- **ResolutionPlaybackService** — plays a round's resolution back on every screen. Commits the final state to the store at once (it stays the source of truth), then plays the beats from `playback-timeline.ts` and exposes what's been shown so far as signals: token positions, revealed HP (`hpOf`), defeats (`isDefeated`), conditions (`conditionsOf`, 3B.4), auras and floating text; feed lines are added beat by beat. Resets on `ClearEncounter` / `EncounterStarted`
- **playback-timeline.ts** (`core/services/`) — pure builder: `buildTimeline(payload)` turns the ticks into timed beats (per tick: one beat per movement cell → one attacks beat with auras (grey miss / green hit / red was hit / soft green healed), `-n` / `+n` / MISS text and HP → a defeats beat (going down shows DOWN) → a revives beat (healed back up shows UP) → an effects beat for stabilizes and ability conditions (blue / purple aura and the condition's name, 3B.4); Defend's Guarded and blocked actions ("⛔ STUNNED", 3B.4 PR 3) show with the tick's first beat; a short idle beat for quiet ticks; after the last tick, a `periodic` beat for conditions' end-of-round damage and healing (orange `🔥-3` / `☠-2`, green `+n`) and a defeats beat for anyone it drops, an end-of-round beat for the bleedout countdown and an `expiries` beat for conditions that ran out). Reactions (3B.6) play inside the movement beat of the step they fired on: an orange lunge and "OPPORTUNITY" on the reactor, `⚔ -n` / MISS and HP on the mover, DOWN for a mover it dropped (whose token stops there); that beat holds for `reactionMs`. A prepared reaction (3B.6 PR 2) is labelled "⚡ BRACE"; its watcher gets a 👁 badge (`PlaybackBeat.watching`, shown via the service's `watchingOf`) from the first beat of its tick until it fires, and an end-of-round `unused` beat ("👁 unused") takes off the rest. Attack triggers (PR 3, step 0) cue on the tick's attacks beat: "⚡ PARRY" with a blue shield aura, "⚡ INTERCEPT" on the interceptor (the attack lands on them), their feed line before the attack lines. Durations are in `PLAYBACK_TIMING`. New animations = a new cue on `PlaybackBeat`, filled here and rendered from the service
- **DevService** — randomUser(), randomCharacter() helpers for testing
- **AuthInterceptor** — adds Bearer token to all HTTP requests

### Shared Contracts
- `contracts/openapi.json` — OpenAPI 3 spec generated from Swagger; source of truth for REST DTOs
- `contracts/pathfinding-cases.json` — pathfinding cases (3M.2) run by both `PathfinderTests.SharedCase` (server) and `pathfinding-cases.spec.ts` (client): map rows or a blank grid, from, to, blocked / noEnd cells, `path` or `toward` mode, expected path and cost. A new path rule: add rows here first
- `contracts/line-of-sight-cases.json` — line-of-sight cases (3M PR 3) run by both `LineOfSightTests.SharedCase` (server) and `line-of-sight-cases.spec.ts` (client), each case both ways round: map rows or a blank grid, from, to, `clear`. A new sight rule: add rows here first
- `contracts/plan-validation-cases.json` — plan-validation cases run by both `PlanValidatorTests.SharedCase` (server) and `plan-validation-cases.spec.ts` (client `validatePlan`). A new or changed plan rule: add rows here, then implement it in `PlanValidator` and `plan-queue.ts`; expected errors are the server's exact messages
- `client/src/app/contracts/api-contracts.generated.ts` — TypeScript types generated from `openapi.json` via `npm run codegen`
- `client/src/app/contracts/hub-contracts.generated.ts` — TypeScript interfaces generated from C# records in `server/src/RpgGame.Api/Contracts/Hub/` via `npm run contracts:hub` (runs `client/scripts/generate-hub-contracts.js`). Committed to repo. Do not edit by hand.

### Contract Generation
```bash
cd client
npm run codegen        # Regenerate REST types from contracts/openapi.json
npm run contracts:hub  # Regenerate SignalR hub types from C# Hub/ records
```
Run `contracts:hub` after adding or changing any record in `server/src/RpgGame.Api/Contracts/Hub/` (excluding `ServiceResults.cs`). CI fails if the committed generated file is out of date.

### Server Services (`RpgGame.Api/Services/`)
- **ICurrentUserAccessor / HttpCurrentUserAccessor** — abstracts `HttpContext.User` claims into `UserId`/`UserName`; injected into controllers instead of accessing `User` directly
- **IRedisGameState / RedisGameState** — Singleton; encapsulates all Redis reads/writes (players, pending monsters, active encounter, map, live HP, planned actions, lock-ins, defeated set). All hub logic goes through this interface rather than touching `IConnectionMultiplexer` directly.
- **ISessionService / SessionService** — Scoped; `JoinSession` (DB lookup, character validation, campaign member auto-join, Redis player upsert)
- **IEncounterService / EncounterService** — Scoped; `StartEncounterAsync` (DB persist, map/HP seed, round 1 planning), `AddMonsterAsync`, and `EndEncounterAsync` (Ended status + GameEvent, then clears Redis encounter state)
- **IPlanningService / PlanningService** — Scoped; `PlanAction`, `LockIn`, `ForceResolve`, `PlanEnemyAction`, `LockInEnemies`; decides when all living combatants are locked in. Validates with the combatant's conditions from Redis; refuses any plan for one that can't act this round, and `LockIn` skips such combatants (a no-op if they're all the user's)
- **IResolutionService / ResolutionService** — Scoped; `ResolveRoundAsync` is an **adapter** around `RpgGame.Rules.RoundResolver`: loads state via `EncounterStateLoader`, maps it to `EncounterState` + plans, calls the resolver with the injected `IDiceRoller`, maps the `RoundOutcome` to `ResolutionPayload`, then persists (GameEvents to DB before Redis mutations)
- **ResolutionFeedFormatter** — `internal static`; feed text for attack/effect results (presentation stays in Api). Strings are pinned byte-for-byte by tests
- **RulesWireMapping** — `internal static`; hub wire strings (`"melee_attack"`, …) ⇄ Rules enums
- **IDiceRoller** (from Rules) — chosen by `DiceSetup`: a `RandomDice` singleton, or with `Dice:Seed` set (env `Dice__Seed`; Development and E2E environments only, anywhere else the API refuses to start) `RoundSeededDice`, which `ResolutionService` turns into fresh `SeededDice` per round (`ForRound`), so a round's rolls depend only on the seed and round number. Tests inject `ScriptedDice` (unit) or `TestDice` (integration). `ResolutionService` maps Redis plans in combatant order (records come in `SortOrder`), not Redis order: the plans hash holds long values, so Redis iterates it in hash order of the (random) keys
- **IRoundOrchestrator / RoundOrchestrator** — Scoped; `ResolveAndAdvanceAsync` is the single post-lock-in flow (cancel timer → `AllLockedIn` → resolve → `ResolutionCompleted` / `CombatantDefeated` → playback delay → `EncounterEnded` or the next planning phase). `StartPlanningPhaseAsync` is the single way a planning phase opens (round 1 from `StartEncounter`, later rounds from resolution): `PlanningPhaseStarted` → timer → AI planning → one `PlayerLockedIn` per AI combatant → auto lock-in of anyone who can't act (one `PlayerLockedIn` each; if that leaves nobody to wait for, the round resolves straight away). Broadcasts via `IHubContext<GameHub>`, so the hub and the timer share it
- **IAiPlanningService / AiPlanningService** — Scoped; adapter around `EnemyAi`: loads state, plans every living AI combatant without a plan yet (a GM override wins), stores the plans and locks them in. Teams come from `CombatantType` for now. `LockInUnableToActAsync` (3B.4 PR 3) locks in every standing combatant that can't act this round (Stunned or 0 AP) with an empty plan and says whether everyone is now locked in
- **EncounterStateLoader** — `internal static`; builds the Rules `EncounterState` (plus persistence records) from Postgres (combatants and their stored profiles) + Redis. Shared by resolution and AI planning
- **AbilityCatalog** (`Abilities/`) — loads and validates `abilities.json` (stops the API naming the broken ability); loaded by `CombatProfileCatalog.FromAppDirectory()` and registered from it. `AbilityMapping.ToRules` turns stored `AbilityValues` into the Rules `AbilityDefinition`. An `apply_condition` effect gets a copy of its condition from the `ConditionCatalog` (`AbilityCatalog.Conditions`)
- **ConditionCatalog** (`Conditions/`, 3B.4) — loads and validates `conditions.json` (stops the API naming the broken condition; `guarded` is reserved: built into Rules, exposed as `ConditionCatalog.Guarded`). `ConditionMapping` turns stored `ConditionValues` / `ActiveConditionValues` into Rules conditions and back
- **CombatProfileCatalog** (`CombatProfiles/`) — Singleton; loads and validates `profiles.json` at startup (stops the API naming the broken profile), resolving each profile's `abilities` ids. `Snapshot()` copies a preset into a `CombatProfileValues`; `CombatProfileMapping.ToRules` turns stored values into the Rules `CombatProfile`. Defaults: `skirmisher` (party), `grunt` (enemy)
- **CombatantDtos** — `internal static`; builds `CombatantDto` / `PlanningCombatantDto` (including `profileId`, `profileName`; on planning rows `movementRange` / `maxAp` are the effective values for the round, with `baseMovementRange` / `baseMaxAp` and `blocks` (3B.4 PR 3))
- **EncounterLaunch** — `internal static`; the shared second half of starting an encounter (Redis active encounter, map, live HP, EncounterStarted/PlanningPhaseStarted payloads; `MapDtoFor` builds the wire map with every 3M field: terrain rows, the terrain table, empty ley points, null heights). Used by `EncounterService` and `QuickBattleService`
- **MapCatalog** (`Maps/`, 3M.2) — Singleton, registered before `BattlePresetCatalog`; loads and validates `Maps/*.json` (`id`, `name`, `description`, `terrain` rows 5–60 a side, `spawns.party` / `spawns.enemy` on floor and distinct; stops the API naming the file, row and column). `MapEntry.ToBattleMap()` turns the Redis snapshot into the Rules map
- **IQuickBattleService / QuickBattleService** — Scoped; lists presets and starts a Quick Battle (campaign, GM membership, session, encounter, combatants with preset stats, timer off)
- **BattlePresetCatalog** (`QuickBattle/`) — Singleton; loads and validates the preset files at startup (needs `CombatProfileCatalog` to resolve each combatant's profile + overrides)
- **EncounterEndCheck** — `internal static`; decides whether a round ended the encounter and who won (sides from `CombatantType` for now)
- **IPlanningTimer / PlanningTimerService** — Singleton; per-encounter countdown (`Task.Delay` + CTS); on expiry defaults unplanned combatants to defend and calls `RoundOrchestrator` in a fresh scope
- **GameActionException** — custom exception with `bool IsActionRejected`; thrown by services. Hub catches `IsActionRejected: true` and sends `ActionRejected` to caller; `IsActionRejected: false` propagates as `HubException`.

`GameHub` is a thin orchestrator — business logic lives in the scoped services above.

### Swagger / OpenAPI
- `Swashbuckle.AspNetCore` generates docs at `/swagger` in Development
- `ResponseTypeOperationFilter` reads `[ProducesResponseType]` attributes to populate response schemas
- `swashbuckle.aspnetcore.cli` installed as a local dotnet tool (`server/.config/dotnet-tools.json`) for spec generation

### Components (`client/src/app/features/`)
- **LobbyComponent** (`/`) — hosts AuthPanel, QuickBattleStart, PlayerJoin, GmFlow and the connected-player list; swaps to CombatLayout when an encounter is active
  - **QuickBattleStartComponent** — preset dropdown + Start Quick Battle (via `QuickBattleService`, which also restarts and leaves)
  - **AuthPanelComponent** — register / login / ⚡ Quick Register
  - **PlayerJoinComponent** — join code + display name + character select
  - **GmFlowComponent** — create campaign → start session → connect → add monsters (name, combat profile, AI toggle) → pick a map (blank 20×20 or a map file, via `MapCatalogService` → `GET /api/maps`, 3M.2) → start encounter
- **CharacterComponent** (`/character`) — character list + CRUD form with a combat profile picker (via `CombatProfileService`); ⚡ Quick Create Random
- **CombatLayoutComponent** — three columns: CombatSidebar (EncounterTracker) | RoundBanner + Grid | Feed
- **EncounterTrackerComponent** — combatant HP table (with each combatant's profile name), lock-in checkmarks, status (DOWN (n) / STABLE / DEAD) as revealed by playback, cooldown chips and condition chips
- **ConditionChipsComponent** (3B.4) — a combatant's conditions as chips (purple harmful, blue beneficial, duration in words, tooltip with what each does); `compact` shows lettered dots, used above grid tokens. Wording lives in `condition-format.ts` (pure: `describeDuration`, `describeModifiers`, tooltips), also used by the ability bar and the round timeline
- **RoundTimelineComponent** (in CombatSidebar) — the round as lanes: one row per combatant, one column per tick (action icon, AP cost, outcome colour), built by `round-lanes.ts` (pure) from `ResolutionPayload.queues` + ticks (a move that drew an opportunity attack gets a small ⚔, with the roll in its details, 3B.6; a prepared reaction shows 👁 on its tick, a faint bar while it keeps watching and ⚡ where it fired, PR 2; an attack's details show "(+4 Parry)" after the dodge and "(intercepted)" after an interceptor, PR 3). Follows playback (outcomes revealed as they play, details with rolls for the current tick); afterwards stays up as "Last round" and a tick header click shows that tick's details
- **RoundBannerComponent** — round number, phase, timer, lock-in count; during playback, "Tick n of m" and the part of the tick playing (Movement / Attacks / Defeats)
- **MapViewportComponent** (3M.1) — hosts the board (the grid projects its cell and token layers in) and owns the camera as view state (signals, not NGXS): drag to pan (under 5 px is still a click), middle-drag, arrows / WASD, edge buttons; wheel zooms around the pointer, + / − (0.4–2×), Fit, ◎ / C centres on the selected character; 🎥 follow (kept in `localStorage`) eases to `ResolutionPlaybackService.focusCells` each beat, paused until the next round if the user moves the camera. Start framing: fit if cells stay ≥ 19 px, else zoom 1 on the party, re-applied on resize until the camera moves. A viewport-sized `<canvas>` under the board draws the visible map (`map-render.ts`, pure: floor, grid lines and, from 3M.2, walls (`--map-wall` / `--map-wall-edge`) from the `terrain` input; later PRs add ley points, terrain, heights); camera maths in `camera.ts`. The toolbar sits above the map so it never covers a cell. `MapCameraService` lets the tracker centre on an off-screen combatant
- **rules/line-of-sight.ts** (3M PR 3) — the client's twin of `LineOfSight` (`lineOfSightClear`, `blocksSight`); `line-of-sight-cases.spec.ts` runs `contracts/line-of-sight-cases.json`. `grid-highlights.ts` uses it for `outOfSight` (targets greyed with "No line of sight from (x, y)" from where the planner's queued moves end: an armed ability's possible targets, else enemies; still clickable) and `sightWarning` (the action bar's "No line of sight from (x, y) right now" for a queued attack at a hidden target)
- **rules/pathfinder.ts** (3M.2) — the client's twin of the server's `Pathfinder` (pure, no Angular): `findPath`, `pathCost`, `pathToward`, `reachable`, `canStep`, `BattleGrid` (`blankGrid`, `gridFromTerrain`, `isWall`), `PathObstacles`; `pathfinding-cases.spec.ts` runs `contracts/pathfinding-cases.json`. `plan-queue.ts` measures moves with it (`moveCost`, `walkQueue(…, grid)`, `estimateMoveToTarget(…, grid, obstacles)` with its path, `abilityCellError(…, grid)`; `validatePlan` takes `terrain` in `PlanFacts`); `grid-highlights.ts` shows reachable cells by path (`obstaclesFor`: enemies and bodies block, allies pass), the hover path preview (`movePath`, a forecast after the first action), Dash and Charge by path, and the threat preview on the real path
- **GridComponent** — the board's cells (32 px, transparent over the canvas; walls take no clicks, 3M.2) and tokens, with an SVG dotted line for the hovered move's path, any size up to 60×60, OnPush and signal-based; every cell highlight comes from one `computed()` over `grid-highlights.ts` (`computeHighlights`: move range, ability reach, Dash cells, Charge path, threats, ghosts, as class strings and tooltips per cell) (3B.6 PR 1: a **🏃 Disengage** toggle next to Defend makes the next move click queue a 2-AP Disengage; while the move highlight is up, cells whose path leaves the reach of an enemy standing there at planning time are hatched red with a "Provokes an opportunity attack from …" tooltip, via `provokedBy` in `plan-queue.ts`; 3B.4 PR 3: the action bar names conditions that change the budgets, "AP 0/3 (-1 Weakened)", "🦶 2 (-2 Slowed)"; a Rooted character gets no move highlight; a character who skips the round shows "⛔ … — Stunned, skips this round" instead of the buttons and counts as planned for Lock In All); each click appends to the selected character's queue (a cell in range → move, measured from where the queued moves end; a token → melee if in reach of that spot, else ranged). The action bar shows `AP n/max`, the numbered queue, undo / clear, Defend and Lock In. AP helpers live in `state/encounter/plan-queue.ts` (mirrors `PlanValidator`; `validatePlan` is the whole-queue check, run with the server against `contracts/plan-validation-cases.json`). GM sees GmEnemyPlanner + ⚡ Force Resolve. Clicking a downed ally whose position the selected character's queued moves end next to queues Stabilize (3B.5); downed tokens pulse red with a bleedout badge, stable ones are teal-ringed. Tokens are drawn in a `.token-layer` over the cells (one element per combatant, tagged `data-x`/`data-y`) and glide with CSS transitions during playback; auras and floating text render there from `ResolutionPlaybackService`
- **AbilityBarComponent** — one button per ability of the selected combatant (name, AP, cooldown ⏳ n; disabled when on cooldown, already queued or unaffordable, mirroring `PlanValidator` via `plan-queue.ts`). Clicking arms it; the grid then highlights its reach and legal targets, and a click on a target queues it (Esc cancels). A multi-target ability collects picks (numbered rings, **Done (n/count)** or Enter to fire at fewer); one that finds its own targets (Cleave) shows its area and queues on **Use …**, a grid click or Enter; with an ally ability armed, clicking your own character targets them. Dash highlights the cells it can reach in amber (on top of the move range) and queues on a click; Charge previews its expected run when you hover a target. A prepared reaction (3B.6 PR 2) is blue with 👁 and its trigger in the tooltip; clicking it queues it at once (no target), after which nothing more can be queued (the grid ignores clicks, the action bar shows "👁 Watching …", undo removes it). Used by the grid's action bar and `GmEnemyPlannerComponent`
- **GmEnemyPlannerComponent** — select a monster, queue actions via grid clicks, abilities or 🛡 (AP-limited), clear, Lock In Enemies
- **QuickBattlePanelComponent** — Quick Battle only: preset name, Force Resolve, Restart, Leave
- **EncounterResultComponent** — overlay when `EncounterEnded` arrives: Victory/Defeat/Draw, Return to lobby, Play again (Quick Battle)
- **FeedComponent** — timestamped combat log, oldest line first (each encounter opens with "— Battle Start —", added when `EncounterStarted` arrives); fills the right column and scrolls inside itself, following new lines while you're at the bottom, with a "Jump to latest" button (and a count of new lines) when scrolled up; unread badge. Lines stay plain text in `FeedState`; `feed-format.ts` (pure) styles them for display: round headings > tick headings > events, party names blue, enemy names red, damage orange, misses grey
- **EncounterPreviewComponent** (`/preview`) — offline UI sandbox seeded with mock NGXS state (no server needed); toggle GM/player and planning/resolving

### Nginx Proxy (`client/nginx.conf`)
The Angular container proxies:
- `/api/` → `api:8080`
- `/hubs/` → `api:8080` (with WebSocket upgrade headers)
- All other routes → SPA fallback (`index.html`)

### Environment Variables
Loaded from `.env` at project root (see `.env.example`):
- `DB_USER`, `DB_PASSWORD` — PostgreSQL credentials
- `JWT_SECRET` — must be ≥32 chars for HMAC-SHA256

### Port Mapping

**Local dev (`docker-compose.yml`):**
| Service | External | Internal |
|---------|----------|----------|
| Client (Nginx) | 4200 | 80 |
| API (.NET) | 5000 | 8080 |
| PostgreSQL | 5432 | 5432 |
| Redis | 6379 | 6379 |

Host-run API (`dotnet watch`) listens on 5291; the Angular dev server proxy targets that port.

**Production (`docker-compose.prod.yml`) — bound to 127.0.0.1 (behind reverse proxy):**
| Service | External | Internal |
|---------|----------|----------|
| Client (Nginx) | 4201 | 80 |
| API (.NET) | 5001 | 8080 |
| PostgreSQL | 5433 | 5432 |
| Redis | 6379 | 6379 |

### EF Migrations
Migrations live in `RpgGame.Infrastructure/Data/Migrations/`. They run automatically via `db.Database.MigrateAsync()` on API startup — no manual `dotnet ef database update` needed in Docker. 24 migrations through `AddEncounterMap`.

### Branching Convention

```
feat/<short-description>     e.g. feat/death-saves
refactor/<short-description> e.g. refactor/extract-redis-game-state
fix/<short-description>      e.g. fix/initiative-roll-bug
```

All branches target `master`. Branch protection requires CI to pass and a PR before merging (no direct pushes). Keep PRs to one roadmap slice — the first Phase 3 attempt merged four slices at once and had to be reverted wholesale (PR #60).

### CI/CD (GitHub Actions)
`.github/workflows/ci.yml` runs on PRs to `master`:
- **build-server** — `dotnet build`, then the Rules and Api unit tests, then the integration tests (Testcontainers; Docker is on the runner)
- **test-client** — contract-drift check (`npm run contracts:hub` must produce no diff) + Karma unit tests (Firefox headless)
- **e2e** — builds the full stack with Docker Compose and runs the Playwright suite in `e2e/`; uploads the HTML report on failure

`.github/workflows/deploy.yml` triggers on push to `master`:
1. **build-and-push** — builds API and client Docker images, pushes to GHCR (`ghcr.io/nathanarvan/rpg-api:latest`, `ghcr.io/nathanarvan/rpg-client:latest`)
2. **deploy** — SSHs into the DigitalOcean droplet (`/opt/rpg/`), writes `.env` from GitHub Secrets, pulls latest images, runs `docker compose -f docker-compose.prod.yml up -d`

`.github/workflows/mirror-to-public.yml` mirrors the repo to a public copy.

**Required GitHub Secrets:** `DROPLET_HOST`, `DROPLET_SSH_KEY`, `DB_USER`, `DB_PASSWORD`, `JWT_SECRET`, `GHCR_PAT`

### Tests
- **Server (xUnit + Moq + EF InMemory)** — `server/tests/RpgGame.Api.Tests/`: `EncounterServiceTests`, `PlanningServiceTests`, `ResolutionServiceTests` (+ `ResolutionServiceCharacterizationTests`, which pin exact feed text, roll order, persistence and known quirks using `ScriptedDice`), `CombatProfileCatalogTests`, `BattlePresetCatalogTests`, `QuickBattleServiceTests`. `TestProfiles` gives tests the shipped profile catalog and a `Values(...)` builder. Redis is mocked via `IRedisGameState`.
- **Api integration (xUnit + Testcontainers, needs Docker)** — `server/tests/RpgGame.Api.IntegrationTests/`: `Redis/` tests `RedisGameState` against a real Redis (round trips plus the key names, types and stored formats in the Redis key table above — change a key and update both). `Hub/` runs the real API (`ApiFactory`: `WebApplicationFactory<Program>` on Postgres + Redis containers, `TestDice` scripted per test, no playback delay, presets from its own `Presets/it-*.json`) and drives it with `HubClient` (a registered user on a real SignalR connection that records every broadcast as raw JSON); `ContractShape` checks every received payload against `hub-contracts.generated.ts`. A new broadcast needs an entry in `ContractShape.PayloadInterface`. New Redis state (e.g. 3B.4 conditions) gets a round-trip test there; 3C per-player visibility goes in `Hub/` with two `HubClient`s.
- **Rules (xUnit only, no Moq/EF)** — `server/tests/RpgGame.Rules.Tests/`: `RoundResolverTests`, `EnemyAiTests`, `ConditionTests` (3B.4), `PathfinderTests` (3M.2, incl. the shared `pathfinding-cases.json`), `LineOfSightTests` (3M PR 3, incl. the shared `line-of-sight-cases.json`), `DiceTests`, `ModelTests`, and `ScenarioTests`, which runs every `Scenarios/*.json` (designer-writable scenarios of one round or several; see `Scenarios/README.md`).
- **Client (Karma/Jasmine)** — specs for all NGXS state slices (`state/*/*.state.spec.ts`), the pure modules and components. Build hub contract objects and combatants with `client/src/app/testing/builders.ts` (`makePayload`, `makeTick`, `makeAttack`, `makePlanningCombatant`, `makeAbility`, …: defaults + `Partial<T>` overrides), never as full object literals; when a contract gains a required field, add its default there (the `/preview` mock data uses them too).
- **E2E (Playwright)** — `e2e/tests/`; see the command section above.
