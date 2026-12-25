# Sprint — H2.2: Enemy AI Restructure

> **Purpose:** Implementation guide for slice H2.2. Hand this to Claude Code alongside `CLAUDE.md`. The design is locked in `docs/design/ENEMY_AI.md` (EA1–EA14); this doc turns it into PRs, settles the implementation details the design left open, and lists contracts and tests. For the high-level plan see `ROADMAP_STRATEGIC.md` (Slice H2.2, Horizon 2 decisions Q23–Q25). Related: `WORLD_MAP.md` WM7 (what a retreat costs), `ITEMS.md` IT8 / IT15 (escaped enemies drop nothing; charges in Resources), `CLASSES_AND_PROGRESSION.md` CP17 (class content reaching the AI), `SPRINT_3C.md` V13 / H8 (the AI and fog today).
>
> **Status:** ✅ **Locked 2026-12-23.** The four decisions with a real alternative (monsters by type, a retreat before the world map, escaping on round 1, the PR split) were chosen explicitly, each as recommended ([Resolved questions](#resolved-questions-2026-12-23)); the rest were accepted as written. Weights, caps and thresholds are starting points, tuned without reopening the doc. Note any change made during implementation here, as the earlier sprint docs did.
>
> **Goal:** `EnemyAi` becomes a **scoring AI** (generate candidate AP queues from ability data → score them by weighted considerations in expected HP → pick the best) that makes the same plans as today's rule chain, so every class ability, and every later item power made of existing effect kinds, is used by the AI with no AI change. Behaviours are weight profiles in JSON; beasts fight on instinct and **flee off the map edge** with an **Escape** action that anyone can use (a party that all escapes has **retreated**). Enemies plan on what their team actually sees. An AI-vs-AI harness reports win rates for tuning classes and, later, items.

---

## Requirements

| # | Requirement | Where | PR |
|---|---|---|---|
| G1 | `Rules/Ai/`: knowledge, candidate generator, considerations, scorer, team intent | F1–F6 | 1 |
| G2 | Hit chance and damage estimates share their maths with the resolver | F4 | 1 |
| G3 | A `standard` weight profile that reproduces today's plans | F7 | 1 |
| G4 | A comparison test: old vs new AI over every AI scenario and `EnemyAiTests` setup, listing differences | F8 | 1 |
| G5 | Each plan carries its reasons (top considerations) | F9 | 1 |
| G6 | Planning 10 combatants on 60×60 in under 50 ms; deterministic | F10 | 1 |
| G7 | Differences reviewed; incidental ones re-pinned by intent; new AI the default; old chain deleted | S1–S4 | 2 |
| G8 | **Escape** (`"escape"`, 1 AP) on a map-edge cell; status `Escaped`; out of the fight | E1–E5 | 3a |
| G9 | A party that all escapes has **retreated**: `winningSide` `retreat`, results written back | E6–E7 | 3a |
| G10 | Escape on the wire, in the action bar, in playback, the feed and the tracker | E8 | 3a |
| G11 | `Ai/behaviours.json` validated at startup, snapshotted on the combatant; `behaviour` on profiles and presets | B1–B3 | 3b |
| G12 | `instinctive` behaviour with fleeing (retreat cells, edge cells, Escape) | B4–B5 | 3b |
| G13 | Monsters given behaviours by type; a Quick Battle that shows fleeing | B6 | 3b |
| G14 | Reasons in the API log and, in dev builds only, in the GM view and Scene Lab | B7 | 3b |
| G15 | `AiKnowledge` from the team's sight and its own last known positions (fog respected) | K1–K4 | 4 |
| G16 | AI-vs-AI balance harness | H1–H5 | 5 |
| G17 | Unit tests per consideration, generator legality, behaviour tests, scenarios with `expect.aiReason`, E2E per PR | A1–A3 | all |

**Not in scope:** the `tactical` and `strategic` behaviours (tuned against real classes and items in the AI tier slices, EA4 / EA10; see D1); predicting player movement (EA resolved question 5); Pick Up candidates (H2.3b); Objective consideration (4.4); the world-map side of a retreat (going back a node, the haul: H2.4, `WORLD_MAP.md` WM7); class abilities for monsters (Q7).

---

## Decisions

### Framework (F) — PR 1

#### F1. Code layout

Everything in `RpgGame.Rules/Ai/` (namespace `RpgGame.Rules.Ai`), pure, no dice, no dependencies, as EA1:

| Type | Job |
|---|---|
| `AiKnowledge` | The encounter as one team knows it: the combatants it knows (positions, HP, conditions, cooldowns, profiles), plus per-round caches built once: distance fields per AI combatant (`Pathfinder.DistanceField`), each known enemy's **threat map** (cells it could hit next round: reach / range after its movement budget, sight, heights), ley field, heights. Built by `AiKnowledge.Build(state, team, options)`; PR 4 adds the fog-aware source (K1) |
| `CandidateGenerator` | `Generate(knowledge, self, intent, behaviour) → IReadOnlyList<Candidate>`; four parts (EA2) |
| `Candidate` | The queue (`IReadOnlyList<PlannedAction>`), where it ends, the path(s) it walks, the targets it touches, and the predicted effects per target (expected damage, heal, conditions) that considerations read |
| `IConsideration` + one class each | `Damage`, `Drop`, `Healing`, `Conditions`, `Risk`, `Position`, `Resources` (EA3). Each returns a `Score(double Value, string? Note)` in expected HP |
| `Behaviour` | Weights, `Targeting` (`Best` / `Nearest`), `Flee` (`BelowHpPercent`), `UsesReactions` (EA4) |
| `Scorer` | Σ weight × consideration; keeps the parts for reasons (F9) |
| `TeamIntent` | Reserved cells and paths, expected damage planned per target, healing planned per ally (EA6) |
| `AiPlan` | The chosen queue + its `AiReason`s |
| `EnemyAi.PlanRound` | Entry point, signature unchanged; a new `EnemyAi.PlanRoundWithReasons` returns `AiPlan`s. During PR 1 the old chain moves to `Ai/LegacyEnemyAi.cs` unchanged and `PlanRound` still calls it |

`AiPlanningService`, GM overrides, auto lock-in and every caller see no change in PR 1.

#### F2. Knowledge in PR 1

Exactly today's rule (`SPRINT_3C.md` H8): every combatant except Hidden enemies, per team. The multi-team split that `PlanRound` does today (one pass per AI team when someone is Hidden) becomes "one `AiKnowledge` per team", always. Defeated combatants are known (bodies cost movement, a Downed ally can be healed).

#### F3. The candidate generator

As EA2, with these details:

- **Candidate cells:** the current cell; per known enemy (up to the **4** nearest by path cost, plus any enemy below half HP), the **3** cheapest reachable cells in melee reach of it and the **3** cheapest that see it within the range of each ranged option; the best **3** reachable cells by height, ley power (if it has affinities) and "seen by fewest known enemies"; (PR 3b) retreat and edge cells when fleeing. Deduplicated; capped at **24** cells, nearest-first.
- **Movement options per cell:** a plain move; a Disengage instead when the path provokes (and the AP allows); each ready movement ability whose data can end there (Dash / Charge / Rampage / Vanish: read from `MoveEffect` and targeting, not by id).
- **Main options:** for each target in reach from the cell: basic attacks repeated while AP lasts; each ready attack ability, then basic attacks with what's left; multi-target abilities with their best targets (nearest first, up to `Count`); `auto` abilities if they'd find 1+ enemy. Heals, buffs and debuffs from the **opener** slot (before the move: they resolve in tick 1 from where it stands, as today) and, when the AP allows, after the move.
- **Finish options:** each ready prepared reaction whose trigger could happen (the four checks `Finish` does today, generalised: `EnemyEntersReach` → an enemy could walk into reach; `EnemyMovesWithin` → one could move within range; `Attacked` → an enemy is in reach of it; `AllyAttacked` → an ally in range has an enemy next to it); Hide (unseen by every known enemy where it ends); Defend; Call Out is never generated for enemies (no `callout` AI teams; K4).
- **Legality:** every candidate is checked with the same helpers as `PlanValidator` (AP via `RulesConfig.ApCost(type, profile)`, the movement budget along map paths, cooldowns, once per round, prepared last, Rooted / Stunned). The generator test (A1) runs `PlanValidator.Validate` on every candidate of every scenario: zero failures.
- **Cap:** 300 candidates per combatant (EA2). Over it, drop the furthest cells first, then the lowest-value targets.
- **Order** (for ties, F5): opener → cells nearest-first → main options in loadout order → finish in loadout order, Defend last. This is fixed and documented, because ties decide many of the comparison cases (F8).

#### F4. Estimates share the resolver's maths

The resolver's `ComputeAttack` is private and mixes the dice in. Extract the deterministic half into `Rules/AttackMath.cs`: `HitThreshold(attacker, target, attack, context)` (accuracy + high ground + ambush (+ trait hook) + conditions + Channeling + traits vs Dodge + conditions + Parry) and `DamageRange(...)` (die, bonus, multiplier, move bonus, damage dealt / taken, floors). The resolver calls it and adds the roll; the AI calls it and takes P(hit) = (21 − threshold) / 20 clamped to [0, 1] (corrected 2026-12-24 from [0.05, 0.95]: the resolver has no natural 1 / 20 rule) and the die's mean. **The resolver's outcomes don't change**: every `RoundResolverTests`, scenario and characterization test stays green, which is the proof. Conditions' value (EA3) reads `ConditionMath` the same way.

#### F5. Scoring and picking

- Score = Σ weight × consideration value. Highest wins; **ties go to the first in generation order** (F3). Floating point compares with a 1e-6 tolerance so a tie is a tie on every machine.
- Damage's diminishing returns: damage up to the target's HP left (after `TeamIntent`'s planned damage on it) counts 1.0, past it 0.1.
- Drop: P(drop) from the damage distribution (sum of independent hits; exact over ≤ 4 attacks, normal approximation past that) × target value, where **value** = its expected damage per round against the team (best attack option, P(hit) × mean, × attacks per round) + 5 if it has a heal. A target already Downed or Stable has no drop value (it's out of the fight already); a finishing blow on it scores only Damage, at × 0.25. This matches today's "ignore Downed heroes" (`IgnoresDownedHeroes_AndGoesForTheStandingOne`) at `standard` weights.
- Risk: Σ over known standing enemies whose threat map covers the end cell: P(hit) × mean damage × attacks, plus the exact opportunity attacks the path provokes. Allies' bodies don't shield (no cover rule yet).
- Resources: −0.2 per cooldown started, −(2 / charges left) per charge (H2.3), −0.3 per AP unused.

#### F6. Team intent

Combatants plan one at a time in the order given (the Api passes `SortOrder`), as today. After each pick, `TeamIntent` gains its reserved cells and path (later walkers avoid them, exactly as `reservedPaths` / `occupied` / `blockers` do now), the expected damage per target, and the healing per ally. Focus fire and spreading once a kill is likely come from Damage and Drop reading it.

#### F7. The `standard` behaviour

In PR 1 a C# constant (`Behaviour.Standard`); PR 3b moves it to `behaviours.json` with the same numbers. Starting weights: damage 1.0, drop 1.0, healing 1.2, conditions 1.0, risk 0.15, position 0.3, resources 1.0; `targeting: nearest`; no flee; reactions on. `nearest` matters: today's chain commits to the nearest enemy (lowest HP on a tie), and reproducing that needs the generator to offer only that target's attacks, plus heals / buffs on allies. Weights are tuned in PR 1 against F8, without reopening this doc.

#### F8. The comparison test

`AiParityTests` (Rules tests): for every AI scenario (`Scenarios/*.json` with `"ai"`) and every setup in `EnemyAiTests` (factored into a shared `AiSetups` list so both test classes use it), run `LegacyEnemyAi.PlanRound` and the new AI on the same state and compare queues. It doesn't fail on a difference; it **writes the list** (scenario, combatant, old queue, new queue, the new plan's reasons) to the test output and asserts the count is at most a checked-in number (`AiParityTests.KnownDifferences`), so PR 1 can merge with a known list and the number only ever goes down. PR 1's goal: under 10 differences, each one listed in [What changed in PR 1](#what-changed-in-pr-1) with a first guess at incidental vs meant.

#### F9. Reasons

`AiReason(string Consideration, double Value, double Weight, string? Note)`; a plan keeps its top 3 by |weight × value|. A one-line summary, `AiPlan.Describe()`: "Goblin Archer → Twin Shot on Kestrel, Mira: damage 6.1, drop 0.4 × 9; risk −2.0" (EA9). Scenarios can pin `expect.aiReason` (`{ "<combatant>": "damage" }`: the top consideration's name) (A1).

#### F10. Performance and determinism

`AiPerformanceTests`: 10 AI combatants with 5–6 abilities each vs 6 heroes on a 60×60 map with walls, heights and ley points; `PlanRound` under **50 ms** median of 5 runs after a warm-up, asserted loosely at 150 ms so CI noise doesn't flake (the 50 ms figure is printed). The existing `LargeMapWithWalls_PlansQuickly` stays. Determinism: no `Dictionary` / `HashSet` iteration where order matters (lists or `SortedDictionary`), ties by generation order; `SameInput_SamePlans` covers the new AI.

### Switch (S) — PR 2

#### S1. Reviewing the differences

Each difference in F8's list is classed:
- **Incidental** (a tie broken another way, a rule order that didn't matter): the test or scenario is rewritten to pin the **intent** ("heals the Downed ally", "doesn't walk out of reach without Disengaging"), with `expect.aiReason` where it helps. Listed in [What changed in PR 2](#what-changed-in-pr-2).
- **Meant** (the old rule was right): weights or generator fixed until it matches.

Done when the list is empty.

#### S2. Switch and delete

`EnemyAi.PlanRound` calls the new AI; `LegacyEnemyAi.cs` and `AiParityTests` are deleted in the same PR (the rewritten tests are the record). `EnemyAiTests` keeps its name and gains the consideration and generator unit tests' neighbours (A1).

#### S3. Hidden AI combatants

Today's post-pass ("a Hidden AI combatant plans nothing unless it strikes before walking") becomes generator data: while Hidden, a candidate that walks before it strikes is scored with Risk's "spotted" term (its threat as if it were seen) **and** a `−value of staying hidden` term in Position, so holding still wins unless an attack is in reach. If that can't reproduce `ai-hidden-holds-then-ambushes.json` cleanly, keep the rule as an explicit filter in the generator (a documented exception, not a consideration) and note it here.

#### S4. CLAUDE.md

The long `EnemyAi` paragraph in `CLAUDE.md` (Architecture → RpgGame.Rules) is replaced by a short description of `Rules/Ai/` and how to add an estimator or consideration.

### Escape (E) — PR 3a

#### E1. The action

`ActionType.Escape`, wire `"escape"`, **1 AP** (`RulesConfig.ApCosts`, listed in `PlanningPhaseStarted.apCosts`), no target. Usable by **any** combatant, party or enemy (EA14).

#### E2. Where you can escape from

A **map-edge cell**: x = 0, y = 0, x = width − 1 or y = height − 1, that the combatant stands on when the Escape's tick is reached. Every shipped map has open edges (all 7 map files: every edge cell passable except 4 deep-water cells on Marsh). No map-file change: an edge is an edge. ✅ Decided: allowed from round 1, even though party spawns sit on the edge (on the world map a retreat costs a node and resets the encounter, WM7, so it's a choice, not a free exit). (Authored exits can come later as a map field, if edge escapes prove too easy.)

#### E3. Validation

`PlanValidator`: Escape must be the **last** action of a queue (nothing happens after you've left; a prepared reaction can't follow it either), and the cell where the queue's moves before it end must be an edge cell ("Escape needs an edge cell: (x, y) isn't one."). Rows in `contracts/plan-validation-cases.json`; the client's `validatePlan` mirrors it. Not allowed while Rooted? Allowed: Escape isn't a move (the combatant is already on the edge). Stunned: blocked like any action.

#### E4. Resolution

In its tick's **Effects** phase (after attacks, so an attack in the same tick can still drop the escaper first: then it doesn't escape, reported wasted `fell`). Moved off the edge by a forced move (none exist yet) → wasted `not_on_edge`. On success: `CombatantStatus.Escaped` (new; `IsDefeated` stays false, a new `IsOut` = not standing on the map covers defeated **or** escaped), `Position` null, conditions cleared, watching ended, Hidden cleared. Reported in `TickOutcome.Escapes` (`EscapeOutcome(CombatantId)`). From the next tick it's ignored everywhere a combatant is looked up for targets, sight, blocking, triggers, auto targets and the AI (one `IsOnMap` predicate, used where `IsDefeated` is checked for those purposes today; the change is mechanical and the reviewer checks each call site).

#### E5. Persistence

Redis: the escaped combatant joins `encounter:{id}:defeated` (the "out of the fight" set) with `status` entry `escaped:0`, and its map position is removed. `EncounterStateLoader` reads `escaped` into `CombatantStatus.Escaped`. No migration (status lives in Redis; results go through R1 of H2.1).

#### E6. Ending the battle

`EncounterEndCheck` counts a side's combatants **on the map and standing**. A side with none has lost, except:
- **Retreat:** the party has none standing on the map **and at least one party character escaped** this encounter → `winningSide` = `retreat` (the enemies hold the field, the party got out). If the enemy side is also out in the same round, it's a party **victory** (they left a won field).
- Enemies that escaped count as gone: the party wins when every enemy is down or escaped.
- **Draw** stays "both sides down, nobody escaped".

#### E7. Results after a retreat

✅ Decided: written back exactly once like any ending (H2.1 R1–R2), with WM7's rule applied now so H2.4 only adds "back one node":
- **Escaped:** keeps its HP, no injury.
- **Standing on the map:** impossible (a retreat means none are).
- **Downed, Stable or Dead (left behind):** **+2 injuries** (max 3), at least 1 HP (WM7). Recorded as a `character_result` event with `status: "left_behind"`.
- After a **victory** or **defeat**, an escaped character is treated as standing (keeps its HP, no injury).

The overlay says "Retreat" ("The party got away"), lists results as usual ("Bram 1 / 19 HP — left behind (−4 max HP)"). In Quick Battle it's just the overlay, with Play again.

#### E8. Wire and client

- `PlannedActionEntry.type` gains `"escape"`; `TickResult.escapes` (`EscapeResultDto`: combatantId, feed line); wasted reasons `fell`, `not_on_edge`; `CombatantDto.status` / planning rows gain `escaped`; `EncounterEnded.winningSide` gains `retreat`.
- Feed: "Goblin escapes off the map", "Kestrel escapes". Fogged: an enemy escaping out of sight isn't reported (it's a step nobody saw); one seen escaping is ("Goblin escapes"), via `ResolutionViewFilter` at the tick's Effects moment.
- Action bar: an **🏃 Escape** button (1 AP) enabled when the queue's moves end on an edge cell; edge cells get a faint dashed outline while a move is being planned so the player can find them. Planning on the edge with no moves queued enables it straight away.
- Playback: an `escape` exchange (phase `effects`): the token slides one cell off the board and fades, card "🏃 Goblin escapes". Tracker row: "ESCAPED", greyed. The token is gone from the board afterwards.
- `round-lanes.ts`: 🏃 icon.
- Scene Lab: an `escape` scene (an enemy escaping, a hero escaping, one dropped before it could).
- **Rejoin:** `EncounterSnapshot` rows carry `escaped` like any status.

#### E9. The AI and Escape in PR 3a

Not yet: only a fleeing behaviour generates Escape (B5, PR 3b). PR 3a adds the action and the generator's Finish option behind `behaviour.Flee`, so 3b only turns it on. *(2026-12-25: PR 3a came before PR 1, so there was no generator to extend: the Finish option comes with 3b.)*

### Behaviours (B) — PR 3b

#### B1. `behaviours.json`

`server/src/RpgGame.Api/Ai/behaviours.json`, loaded by a `BehaviourCatalog` through `CombatProfileCatalog.FromAppDirectory()` (like abilities, conditions, affinities and classes) and validated at startup (unknown weight names, negative weights, `flee.belowHpPercent` outside 0–90, `targeting` not `best` / `nearest`: the API stops naming the behaviour and field). Format exactly EA4. Shipped entries: `standard`, `instinctive` (D1).

#### B2. Snapshotted on the combatant

`CombatProfileValues.Behaviour` (`BehaviourValues`: id, weights, targeting, flee, usesReactions), null = `standard` (so every existing row reads as today), copied in when the combatant is created like abilities (EA4: later catalog changes don't touch a running battle). `CombatProfile.Behaviour` in Rules (`Behaviour.Standard` when null). Migration `AddBehaviour` (model snapshot only, like `AddTraits`).

#### B3. Naming a behaviour

- `profiles.json`: `"behaviour": "instinctive"` on a profile.
- Battle presets: a per-combatant `"behaviour"` override (enemies only; a party combatant is never AI-planned in a preset).
- `AddMonster` (GM): not in this slice; the GM gets the profile's behaviour. (The monster picker could offer it later.)
- H2.4's encounter definitions will use the same per-monster field (Q24).

#### B4. `instinctive`

Weights as EA4's spirit: damage 1.0, drop 0.5, healing 0.5, conditions 0.5, risk 0.1, position 0.1, resources 0.5; `targeting: nearest`; `flee.belowHpPercent: 25`; `usesReactions: false`. Tuned in Quick Battle (B6's preset) without reopening this doc.

#### B5. Fleeing

As EA7. Below the threshold at the start of planning:
- the generator adds **retreat cells** (the 3 reachable cells furthest from known standing enemies by path cost, out-of-sight ones first) and **edge cells** (the 3 cheapest reachable edge cells);
- weights change: risk × 4, damage × 0.25, drop × 0.25;
- a candidate whose move ends on an edge cell may finish with **Escape**, scored as `+ its own value × 2` in Risk (getting out removes all risk), so an edge in reach almost always wins;
- **cornered** (no candidate cell with less Risk than where it stands, and no edge in reach): it plans as if it weren't fleeing (EA7).
A fleeing combatant's reasons say so: "fleeing (HP 4 / 18)".

#### B6. Monsters by type

✅ Decided: `grunt` and `brute` stay `standard` (every existing preset, E2E and scenario keeps today's behaviour); new **beast** profiles ship with `instinctive`: **`wolf`** (fast, low HP, bite) and **`boar`** (tough, Charge). A new **Wolf Pack** Quick Battle (Woods map, three wolves and a boar vs a party of three) shows fleeing and Escape on the first playthrough: one wolf starts at 30% HP near an edge. `soldier` / `tactical` profiles come with the tier slice (D1).

#### B7. Reasons on show

- **Log:** `AiPlanningService` logs each plan's `Describe()` at Information (replacing today's list of action types).
- **Dev builds only (EA9):** when `Ai:ExposeReasons` is true (set in Development and E2E like `Dice:Seed`; the API refuses it elsewhere), the full `ResolutionPayload` (GM's copy, and Quick Battle's, whose player commands no enemies) carries `queues[].aiReason` (the one-line summary) for AI combatants. Never in a fogged player copy, never at planning time (it would reveal plans). The round timeline shows it as a tooltip on an AI lane's name; 📋 Copy round keeps it, so the Scene Lab shows it too.

### Knowledge and fog (K) — PR 4

#### K1. What an AI team knows

In a **fogged** encounter, `AiKnowledge` for team T is: every ally (always), plus each enemy that a standing member of T **sees** at the start of planning (`Vision.SeenBy`, which already skips Hidden), plus T's **last known positions** of the rest (ghosts), as the party's intel works.

- **Memory:** `IntelTracker` runs for a team key `team:{team}` (e.g. `team:enemy`) after every round, exactly as it does for `party` / `user:{id}` (`ViewerScope.IntelKeys` gains AI teams when the encounter has AI combatants). Stored in the same `encounter:{id}:intel` hash. No Call Out for the AI (K4).
- **A ghost is targetable** only as the party's is (`IntelTracker.Targetable`: gathered in the round just played), and it's a **movement goal** always: an AI with no seen enemy walks toward its freshest ghost (Position consideration "pursue"), and with no ghost either, holds and Defends (or patrols later: not in scope).
- **Unfogged encounters:** unchanged (everything but Hidden enemies).

#### K2. Profiles in knowledge

An enemy the team knows carries its real profile (abilities, HP) as today; hiding numbers from the AI isn't worth the complexity (the party sees HP bars too).

#### K3. Api

`AiPlanningService` builds the team's knowledge input (seen ids from `Vision` + the team's intel entries) and passes it to `EnemyAi.PlanRound` through a new optional `AiKnowledgeInput` (null = unfogged rule), so Rules stays free of Redis and the viewer concepts.

#### K4. Not in scope

AI Call Outs (AI teams share sight already: one team key), AI patrols and searching for Hidden heroes beyond the spot checks the resolver already rolls.

### Balance harness (H) — PR 5

#### H1. Shape

A console project `server/tools/RpgGame.Balance` (references Api for the catalogs, `CharacterBuild` and the preset loader; `InternalsVisibleTo`), run with `dotnet run --project server/tools/RpgGame.Balance -- <preset> [--runs 200] [--seed 1] [--party-behaviour standard] [--max-rounds 30]`. EA13 said "in the tests project"; a tool project keeps the test run fast and gives a real command line. ✅ proposed.

#### H2. A battle

Loads the preset like Quick Battle does (map, combatants, class builds, fog, hidden), sets every combatant AI-controlled, and loops `EnemyAi.PlanRound` (both teams) → `RoundResolver.Resolve` with `SeededDice(seed + run)` until `EncounterEndCheck`'s rule (shared: moved to Rules as `BattleEnd.Evaluate(state)` so the Api and the harness can't disagree) or `--max-rounds` (counted as a draw). Fog follows the preset (the AI plans on its team's knowledge, K1) with `IntelTracker` run in memory.

#### H3. The party's behaviour

`standard` by default (`--party-behaviour` to change). The party never flees unless asked.

#### H4. The report

Plain text (and `--json`), with the per-combatant and per-ability numbers from `BattleStats` (changed 2026-12-24, `SPRINT_H2_2B.md` D1: the same code as the saved battle reports, not the harness's own tallies): win / loss / draw / retreat rates with a 95% interval, average rounds, per combatant (damage dealt, damage taken, times dropped, times it dropped someone), per ability (uses, hit rate, average damage). One line per preset when given several (`--all-class-presets`).

#### H5. In CI

Not a gate. One `[Fact]` in `RpgGame.Api.Tests` runs the harness on Skirmish for 5 runs to keep it compiling and working.

### Deferred (D)

#### D1. No `tactical` in H2.2

EA4's `tactical` and `strategic` aren't shipped: a half-tuned `tactical` in `behaviours.json` would invite presets to use it before it's good. The tier slice (Later) adds it, tuned with the harness against real classes and items. The architecture (Targeting `best`, Risk, Position, TeamIntent) is built and tested here with `best` targeting covered by unit tests.

### All PRs (A)

#### A1. Tests

- **Rules:** a test class per consideration (`DamageConsiderationTests`: P(hit) and mean damage equal `AttackMath` for the same inputs, incl. high ground, ambush, Channeling, traits; `DropConsiderationTests`; `ConditionValueTests`: Stunned, Rooted, a +2 accuracy buff, Burning, each valued from modifiers only; `RiskConsiderationTests`; …); `CandidateGeneratorTests` (every candidate passes `PlanValidator` over every scenario; the cap; generation order); `TeamIntentTests` (two archers spread once the first's damage likely kills); `AiParityTests` (PR 1 only); `AiPerformanceTests`; behaviour tests (an `instinctive` wolf at 20% HP walks to an edge and escapes; a cornered one fights); Escape in `RoundResolverTests` (escapes, dropped first, Stunned, the next tick ignores it) and `PlanValidatorTests` + shared cases.
- **Scenarios:** `expect.aiReason` (F9) added to the scenario format (`Scenarios/README.md`); `ai-flees-to-edge.json`, `ai-cornered-fights.json`, `escape-dropped-first.json`, `rounds-party-retreats.json`, `ai-fog-pursues-ghost.json`, `ai-fog-ignores-unseen.json`.
- **Api:** `BehaviourCatalogTests`, `BattlePresetCatalogTests` (behaviour override, Wolf Pack), `EncounterEndCheck` / `BattleEnd` retreat cases, `EncounterServiceTests` (retreat results: escaped keeps HP, left behind +2 injuries), characterization tests unchanged except new Escape lines.
- **Integration:** a hub test playing a retreat to its `EncounterEnded` with results; a Redis round trip for `escaped:0`; the `team:enemy` intel key.
- **Client:** `validatePlan` shared cases, the Escape button, the escape exchange in `playback-timeline.spec.ts`, round-lanes, tracker status, overlay "Retreat".
- **E2E:** PR 3a: in a Quick Battle whose party starts on the edge, one hero Escapes (gone from the board, "ESCAPED" in the tracker, the battle goes on), then the rest do and the overlay says "Retreat"; PR 3b: Wolf Pack with `seeded-dice` until a wolf escapes ("escapes off the map" in the feed); PR 4: the Fog preset's goblins no longer walk straight at a party they can't see.

#### A2. Docs per PR

`CLAUDE.md` (S4; Escape in Combat Loop, Hub, Redis status values; behaviours; the harness command), `ENEMY_AI.md` (any change, with a note), `ROADMAP_STRATEGIC.md` (status), `Scenarios/README.md` (`expect.aiReason`), this doc's "What changed in PR n".

#### A3. Balance

PR 2 should change no battle's feel (same plans). PR 3b's wolves are tuned in Quick Battle. PR 5's first report (every class preset, 200 runs) is pasted into "What changed in PR 5" as the baseline for H2.3.

---

## PR plan

| PR | Branch | Contents | Depends on |
|---|---|---|---|
| **1** | `feat/h2.2-scoring-ai` | F1–F10: the new AI next to the old one, `AttackMath`, parity test | — |
| **2** | `feat/h2.2-switch-ai` | S1–S4: differences reviewed, new AI default, old chain deleted | 1 |
| **3a** | `feat/h2.2-escape` | E1–E9: Escape, `Escaped`, retreat, results, client | — (3b needs it) |
| **3b** | `feat/h2.2-behaviours` | B1–B7: `behaviours.json`, `instinctive`, fleeing, wolves, Wolf Pack, reasons | 2, 3a |
| **4** | `feat/h2.2-ai-fog` | K1–K4 | 2 |
| **5** | `feat/h2.2-balance-harness` | H1–H5 | 2 (4 for fogged presets) |

✅ Decided: EA12 had Escape inside PR 3; it's split out (3a), because it's an engine + Redis + results + client change of its own (a new action, a new status, a new ending), and it can be built in parallel with PRs 1–2 since it doesn't touch the AI.

---

## Contracts

| Contract | Change | PR |
|---|---|---|
| `PlannedActionEntry.type` | `escape` | 3a |
| `PlanningPhaseStarted.apCosts` | `escape: 1` | 3a |
| `TickResult` | `escapes: EscapeResultDto[]` | 3a |
| Wasted reasons | `fell`, `not_on_edge` | 3a |
| `CombatantDto` / `PlanningCombatantDto` status | `escaped` | 3a |
| `EncounterEndedPayload.winningSide` | `retreat` | 3a |
| `CharacterResultDto` | `leftBehind: boolean` | 3a |
| Redis `encounter:{id}:status` | `escaped:0` | 3a |
| `contracts/plan-validation-cases.json` | Escape rows | 3a |
| `CombatProfileValues` (JSONB) | `Behaviour` (null = standard) | 3b |
| Migration | `AddBehaviour` (snapshot only) | 3b |
| `ResolutionPayload.queues[].aiReason` | dev builds only | 3b |
| Redis `encounter:{id}:intel` | field `team:{team}` | 4 |

`npm run contracts:hub` after each contract change; no new broadcasts (`BROADCAST_TIMING` unchanged); `ContractShape` needs nothing new.

---

## Resolved questions (2026-12-23)

1. **Monsters by type (B6):** new beasts only. `grunt` and `brute` stay `standard`, so existing presets, scenarios and E2E keep today's behaviour; `wolf` and `boar` ship `instinctive`, shown by the Wolf Pack Quick Battle. (Rejected: making `grunt` / `brute` instinctive, which changes every pinned battle; a full bestiary, a content PR of its own.)
2. **A retreat before the world map (E7):** WM7's rule now: `winningSide` `retreat`; escaped characters keep their HP with no injury; Downed, Stable or Dead ones left behind take 2 injuries. (Rejected: 1 injury until H2.4, which would change the rule twice; enemies-only Escape until H2.4.)
3. **Escaping on round 1 (E2):** allowed, from any edge cell. (Rejected: no Escape in round 1; authored exit cells in map files.)
4. **PR split:** Escape is its own PR 3a, buildable alongside PRs 1–2; behaviours and fleeing are 3b. `ENEMY_AI.md` EA12 notes the split.

---

## What changed in PR 1

(to be filled in)

## What changed in PR 2

(to be filled in)

## What changed in PR 3a

Built 2026-12-25, before PRs 1–2 (it depends on neither). E1–E8 as written, except:

- **`IsDefeated` is true for an escaped combatant** (E4 suggested false plus a new `IsOut`). It has always meant "not standing, out of the fight", and every check that skips such combatants (targets, sight, triggers, the AI, planning, lock-in) reads it, so an escaped one is skipped everywhere without touching them. An escape still isn't a fall: it isn't in `DefeatedThisRound`, sends no `CombatantDefeated`, and counts no fall in the battle report.
- **A wasted reason more: `target_escaped`** ("the target got away"), for an attack, heal, condition or Stabilize aimed at someone who left earlier in the round. "Already defeated" would have been wrong.
- **Escapes resolve after the tick's other effects**, before spotting, so a heal or a condition in the same tick lands first. A Stun landing in that tick doesn't stop them (conditions count from the next tick). Someone who fell in an earlier tick reports no escape, only one dropped in the same tick does (`fell`).
- **The party down and every remaining enemy escaped in the same round** is a `party` win (E6: escaped enemies count as gone; a draw needs everyone down).
- `TickResult.escapes` is null when there were none, like the other optional lists.
- **Intel** (3C.2): an enemy a viewer saw escape leaves no last-known ghost; one that left unseen keeps its ghost until that expires.
- **GM:** a monster whose queued moves end on the edge gets a 🏃 button in the enemy planner (E1: any combatant).
- **Battle reports** (`SPRINT_H2_2B.md` M7): final status `escaped`, outcome `retreat` (label and filter).
- **E9:** the AI doesn't Escape. The generator doesn't exist yet, so its Finish option behind `behaviour.Flee` moves to PR 3b.
- The E2E test plays Skirmish (the party starts two cells from the top edge); no new preset was needed.
