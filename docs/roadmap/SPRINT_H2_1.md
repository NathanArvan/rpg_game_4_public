# Sprint — H2.1: Persistent Characters & Classes

> **Purpose:** Implementation guide for slice H2.1. Hand this to Claude Code alongside `CLAUDE.md`. The design is locked in `docs/design/CLASSES_AND_PROGRESSION.md` (CP1–CP17); this doc turns it into PRs, settles the implementation details the design left open, and lists contracts and tests. For the high-level plan see `ROADMAP_STRATEGIC.md` (Slice H2.1, Horizon 2 decisions Q1–Q27). Related: `ITEMS.md` (H2.3 re-splits class bases around kits, IT10), `WORLD_MAP.md` (party, rest and wipe rules this slice prepares for), `ENEMY_AI.md` (how class content reaches the AI, CP17 / EA table).
>
> **Status:** ✅ **Locked 2026-12-23**; all five PRs (1, 2, 2b, 3 and 4) done. Drafted 2026-12-22; the eight decisions with a real alternative (K6 content split, Mass Mend II, T6's Disengage traits, P1 HP storage, P5 abandon, P6 stopgap rest, PR 4 grouping, H2.2 ordering) were chosen explicitly, each as recommended ([Resolved questions](#resolved-questions-2026-12-23)); the rest were accepted as written. Note any change made during implementation here, as the earlier sprint docs did.
>
> **Goal:** A character is a **class at a level** instead of a combat profile preset. Six classes, each different from its first battle, can be tried in one click from Quick Battle. Characters created in the character screen are built from their class, carry their HP and injuries from one battle to the next, and their battle result is written **exactly once**, whatever races between the timer, lock-ins and retries. A player who refreshes the page or drops their connection gets back into the battle at planning. Production Redis survives a restart.

---

## Requirements

| # | Requirement | Where | PR |
|---|---|---|---|
| G1 | A class catalog (`Classes/classes.json`) validated at startup | K1, K2 | 1 |
| G2 | A trait catalog (`Classes/traits.json`): profile modifiers (kind 1) and always-on modifiers (kind 2) | T1–T3 | 1 |
| G3 | Always-on modifiers in Rules, reported in rolls and the feed like Channeling | T3, T4 | 1 |
| G4 | Ability upgrades (`"upgrades"`) replacing their base ability in the loadout | K4 | 1 |
| G5 | `CharacterBuild`: class + level + choices (+ injuries) → `CombatProfileValues` | K3 | 1 |
| G6 | Quick Battle preset combatants can be `class` + `level` + `choices` | K5 | 1 |
| G7 | Two classes complete (Vanguard, Ranger) with their new abilities and a preset | K6 | 1 |
| G8 | The other four classes (Reaver, Rogue, Mystic, Arcanist), their new abilities, a preset per class | K6 | 2 |
| G9 | Signature trait hooks: Bloodlust, Ambusher, Field Medic, Ley-Touched | T5–T8 | 2b |
| G10 | `Character` becomes class-based; migration of existing rows; D&D fields removed | P1, P2 | 3 |
| G11 | Character creation by class; class picker with what each class does | P3 | 3 |
| G12 | Encounters build a character's combatant from its build and start it at its saved HP | P4 | 3 |
| G13 | A character is in at most one active encounter | P5 | 3 |
| G14 | A battle's result (HP, injuries) is written back exactly once | R1–R3 | 4 |
| G15 | A round is resolved exactly once, whatever triggers it | R4 | 4 |
| G16 | Rejoin an active encounter at planning, after a refresh or a dropped connection | R5–R7 | 4 |
| G17 | Redis AOF in production | R8 | 4 |
| G18 | Scenarios, catalog tests, build tests, integration tests for the races and rejoin, E2E per PR | A1–A3 | all |

**Not in scope:** XP, level-ups, the choice screen and respec (H2.5; CP12–CP13); resting, rations, the party and party wipes (H2.4; this slice has a stopgap rest, P6); equipment and kits (H2.3; a class's `base.damage` stands in for its weapon, CP9); later-level 🔧 trait hooks (one small PR each after 2b, CP7; they use their stand-ins); the three ⏳ abilities (Taunt, Smoke, Cleanse: need new effect kinds); classes for monsters (Q7); multiclassing (Q4: `CharacterBuild` takes a list of class entries so it can come later); feed history on rejoin (R6); per-round Postgres checkpoints (Q26).

---

## Decisions

### Classes (K)

#### K1. The class catalog

`server/src/RpgGame.Api/Classes/classes.json`, loaded by a `ClassCatalog` (Singleton) through `CombatProfileCatalog.FromAppDirectory()` like abilities, conditions and affinities, since it needs all three. Format as in CP2: `id`, `name`, `role`, `description`, `base` (every profile field, `profiles.json` names), `perLevel`, `abilities`, `traits`, `leyAffinities`, `proficiencies`, `levels` (`"2"`…`"10"`, each a `gain` and/or a `choice`), plus a `primaryAccuracy` (`melee` | `ranged`) that the catalog checks against the levels 3 / 6 / 9 gains (a typo guard, not a rule).

Startup validation stops the API naming the class and field, for: unknown ability / trait / affinity ids; an unknown `base` / `gain` field; a choice of fewer than 2 or more than 3 options; a level outside 2–10 or a level missing (all of 2–10 are listed, even if only `perLevel` applies, so a class file reads as its whole table); an option prefix other than `trait:` / `affinity:`; a second-affinity option naming the class's own affinity; an upgrade whose base can't be in the loadout by that level on some path (K4); `proficiencies` naming a category outside CP9's list. Proficiencies are stored and shown but do nothing until H2.3.

`GET /api/classes` returns `ClassSummaryDto[]` (id, name, role, description, primary accuracy, the level-1 profile as a `CombatProfileDto`, its traits with descriptions, its ley affinity, its proficiencies) for the class picker (P3).

#### K2. Every class is complete from level 1 to 10

Each class file lists the full CP table. A choice option that needs an ⏳ ability is left out (that choice has two options until the effect kind exists). 🔧 traits gained at later levels ship as their stand-ins (T2). The tables in CP's "The classes" are the content source; numbers are tuned in Quick Battle without reopening anything.

#### K3. `CharacterBuild`

`RpgGame.Api/Progression/CharacterBuild.cs`, `internal static`, pure, no DI: `Build(BuildInput, catalogs) → CombatProfileValues`, where `BuildInput` is `(IReadOnlyList<ClassEntry> Classes, int Injuries)` and `ClassEntry` is `(ClassId, Level, IReadOnlyDictionary<int, string> Choices)` (one entry until multiclassing, CP10). Steps exactly CP10's order: base → `perLevel` × (level − 1) → each level's `gain` up to the level → choices (abilities added; an upgrade replaces its base; traits added; affinity added) → kind-1 traits → (equipment, H2.3) → injuries (CP14: max HP − 10% of the uninjured value per injury, floored, at least 1 each, at most 3).

- **Missing choices** take the first option (CP13's default), so a Quick Battle preset or a character with no `choices` still builds.
- **Bad choices** (an option the level doesn't offer, a level above the character's) are rejected with a message naming the level, so a preset fails at startup and a corrupted character row fails loudly at encounter start.
- **Output:** `ProfileId` = the class id, `ProfileName` = "Ranger 3" (CP10); abilities, conditions and affinities copied in exactly as `CombatProfileCatalog.Snapshot` does; `Traits` (T4) and hook values (T5) filled when non-empty. Loadout order: level-1 abilities, then by the level gained, an upgrade taking its base's slot, so the ability bar doesn't reshuffle when you upgrade.
- **Tests pin the tables:** every class at level 1 equals its row in CP's summary table; one golden profile per class at level 10 with a fixed set of choices.

#### K4. Ability upgrades

`abilities.json` entries may carry `"upgrades": "<base id>"`. Upgrades are ordinary abilities in Rules (the engine never sees the field: it's dropped in `AbilityMapping`). Catalog checks: the base exists, isn't itself an upgrade of something the upgrade also upgrades (no cycles), and an upgrade isn't in a profile's or a class's level-1 `abilities`. Cooldowns are keyed by ability id, so an upgrade has its own (irrelevant in practice: upgrades only change between battles). Display name convention "Twin Shot II", id `twin_shot_2` (CP5).

#### K5. Quick Battle presets

A preset combatant gives either `profile` or `class` (+ `level`, default 1, + optional `choices`, `{ "2": "dash", "4": "trait:steady_aim" }`), never both; `BattlePresetCatalog` rejects both or neither for the party. `class` is party-only for now (Q7; the validator says so). The existing single-value overrides (`hp`, `dodge`, `abilities`, `leyAffinities`, `startHp`, …) apply **after** the build (CP16), so a preset can still pin a number for a test. Existing presets stay on profiles: they're pinned by E2E specs and scenario expectations, and Q13 keeps both forms.

#### K6. Content split ✅ Decided

- **PR 1:** Vanguard and Ranger, complete, with their new abilities: Shield Bash II, Intercept II, Bulwark, Bulwark II, Second Wind; Pinning Shot, Twin Shot II, Mark II, Volley, Volley II, Overwatch II, Aimed Shot (12). Both level-1 traits are kind 1 (Steadfast, Keen Eyes), and the Vanguard's level-10 *Last Stand* stand-in (−1 damage taken) exercises kind 2 with shipped content. A **Classes** Quick Battle preset (Vanguard 1 + Ranger 1 against the Skirmish goblins) and a **Veterans** preset (Vanguard 6 + Ranger 6 with set choices against a tougher band) to show growth.
- **PR 2:** Reaver, Rogue, Mystic, Arcanist and their 26 new abilities; one preset per class (6 in all, Vanguard and Ranger included, replacing **Classes**), each built so the class's signature shows in the first rounds (a Rogue starting Hidden, an Arcanist next to a ley point). Until PR 2b, the four signature hooks are inert (their stand-ins in brackets, where CP gives one; Bloodlust, Ambusher, Field Medic and Ley-Touched have none, so they show their description with "(coming soon)" in dev builds).

Content checks found while drafting:
- **Bulwark** (self + adjacent allies): `Auto` + `Ally` + `IncludeSelf`, range 1. Fine as is.
- **Mass Mend II** ("range 3, can revive"): one `Auto` filter can't take standing **and** Downed allies (`TargetFilter.DownedAlly` is its own filter). ✅ Decided: **drop "can revive"**. Mass Mend II heals standing allies within 3; Miracle stays the Mystic's revive. (Rejected: letting an `Auto` heal with `CanRevive` match both, an engine rule change for one capstone.)
- **Garrote** (Stunned for the rest of the round): a duration of 0 full rounds. Check the condition copy accepts 0; if not, Stunned 1 round and retune.

*Alternative:* one content PR with all six classes. Rejected: PR 1 needs real classes to prove the framework, and two is enough to cover kinds 1 and 2, upgrades, multi-target picks and prepared reactions.

### Traits (T)

#### T1. The trait catalog

`server/src/RpgGame.Api/Classes/traits.json`, loaded by a `TraitCatalog` before `ClassCatalog`. Each entry: `id`, `name`, `description` (the words the class picker and tooltips show), and exactly one of:

```jsonc
{ "id": "keen_eyes", "name": "Keen Eyes", "description": "+2 vision, +1 perception.",
  "profile": { "visionRange": 2, "perception": 1 } }                         // kind 1
{ "id": "unyielding", "name": "Unyielding", "description": "+3 max HP per level gained so far.",
  "profilePerLevel": { "hp": 3 } }                                            // kind 1, scales with level − 1
{ "id": "last_stand", "name": "Last Stand", "standIn": true,
  "description": "−1 damage taken. (Later: adjacent allies bleed out one round slower.)",
  "modifiers": { "damageTaken": { "flat": -1 } } }                            // kind 2
{ "id": "field_medic", "name": "Field Medic", "description": "Stabilize costs 1 AP.",
  "hook": { "apCosts": { "stabilize": 1 } } }                                 // kind 3 (PR 2b)
```

Kind 4 (world traits, Tend Wounds) is rejected by the catalog until H2.4; the Mystic lists it in a separate `worldTraits` array that the catalog skips with a note, so the class file is already complete.

#### T2. Stand-ins

A later-level 🔧 trait ships under its **real id and name** with `"standIn": true` and its bracketed stand-in as kind 1 or 2. When its hook is built, the same entry changes kind: characters who picked it keep the choice (choices store option ids, P1). The description says what it does now and what it will do. `standIn` is shown in dev builds only.

#### T3. Always-on modifiers in Rules

- `CombatProfile` gains `AlwaysOn: IReadOnlyList<TraitModifier>`, `TraitModifier(string Id, string Name, ConditionModifiers Modifiers, TraitGate Gate = TraitGate.Always)`.
- They become derived, never-stored `ActiveCondition`s with id `trait`, one per trait (so each keeps its own attack-kind filter), exactly like Channeling (`LEY_LINES.md` L7). One helper, `Traits.Conditions(profile, hp)`, is the only place that builds them; `ConditionMath` gets them wherever it gets Channeling's.
- **Allowed modifiers:** accuracy, dodge, damage dealt, damage taken (flat / percent / tags), each with an optional attack kind. Movement, AP, periodic effects and blocks are refused by the catalog: budget changes are kind 1, and a permanent block or DoT isn't a trait.
- **Gate:** `Always`, or `BelowHalfHp` (PR 2b, Bloodlust: HP × 2 < max HP, read from live HP at the Attack phase, before the tick's netting, the same moment hit chances are read). Later hooks (Executioner: the *target* below half) add gates here.
- **Harmful-condition rules don't apply:** traits aren't cleared by falling (a fallen combatant doesn't attack anyway), never resisted, never expire.

#### T4. Reporting

Like Channeling, trait effects are reported apart from conditions so the feed can name them:
- `AttackRoll.TraitAccuracy` / `TraitDodge`, `AttackOutcome.TraitDamage` (damage dealt by the attacker's traits plus damage taken from the target's, as one signed number; the parts are in the roll breakdown).
- Feed: the trait's name when one trait changed the number, "traits" when several: "Kestrel hits Goblin for 6 (+2 Steady Aim)", "Bram takes 3 (−1 Last Stand)". Existing lines are unchanged when no trait applies (the characterization tests stay green).
- Wire: `CombatantDto` / `PlanningCombatantDto` gain `traits` (`TraitDto`: id, name, description), shown in the tracker's row tooltip and the token tooltip. `announcement.ts`' `rollParts` / `damageParts` name trait parts ("+ 2 Steady Aim"), shared with `round-lanes.ts` as today.
- Stored: `CombatProfileValues.Traits` (`List<TraitValues>`: id, name, description, modifiers, gate), null when none. Kind-1 traits are already folded into the numbers; they're listed (without modifiers) so the tooltip can show them.

#### T5. Hooks are profile values, not trait names

The rules engine never learns what a class is (CP's Goal), and it shouldn't learn trait names either. Each hook is a **typed value on `CombatProfile`** with a default that changes nothing, read in one place, and a trait's `hook` block sets it. Stored on `CombatProfileValues` only when set (like `OpportunityAttacks`). This also lets a monster profile or an item use the same hook later.

| Hook value | Read by | Trait |
|---|---|---|
| `ApCostOverrides` (action type → AP) | `PlanValidator`, the resolver's AP cut, `EnemyAi`, the client's `plan-queue.ts` | Field Medic (`stabilize`: 1); Relentless, Slippery (`disengage`: 1) |
| `ChannelingPowerBonus` (int) | `Channeling.PowerFor` (only on a ley cell, capped at `MaxLeyPower` 4) | Ley-Touched (+1) |
| `AmbushAccuracyBonus`, `AmbushDamageBonus` | where `AttackRoll.AmbushAccuracy` is worked out; the damage step | Ambusher (+2, +2) |
| `TraitGate.BelowHalfHp` (T3) | `Traits.Conditions` | Bloodlust (+2 `melee` damage) |

#### T6. Field Medic

`ApCostOverrides` on the planning row: `PlanningCombatantDto.apCosts` (only the overridden types; the client merges it over the phase's `apCosts`). New rows in `contracts/plan-validation-cases.json` (a 1-AP Stabilize fitting where a 2-AP one wouldn't). The action bar shows "Stabilize (1 AP)". ✅ Decided: the same value gives Reaver's *Relentless* and Rogue's *Slippery* (`disengage`: 1) their real effect in PR 2b, dropping their stand-ins (+1 move, +1 dodge): two lines of trait JSON and a scenario each. The action bar's Disengage toggle shows its cost from the merged `apCosts`.

#### T7. Ley-Touched

`ChannelingPowerBonus` applies to every use of the power (affinities, aspect-tagged abilities, `channeled` effects, cooldown cuts), only while Channeling (power ≥ 1 before the bonus). The client twin (`rules/channeling-preview.ts` `powerFor`) takes it from the planning row (`channelingPowerBonus`), so "⚡ Channeling Heart (Adept): +4 …" previews right; a shared case in `contracts/ley-field-cases.json` isn't needed (the field compiles the same), but `channeling-preview.spec.ts` pins the cap.

#### T8. Ambusher

The extra accuracy adds to `AttackRoll.AmbushAccuracy` (one number, "(+4 ambush)"); the damage is a new `AttackOutcome.AmbushDamage`, "(+2 ambush)" after the damage. Both only when the existing ambush rule applies (attacking from Hidden, `SPRINT_3C.md` H6).

### Persistent characters (P)

#### P1. `Character` storage

| Field | Change |
|---|---|
| `ClassId` (string) | new; from `CombatProfile` by CP11's mapping (bruiser → reaver, skirmisher → vanguard, scout → ranger, anything else → vanguard) |
| `Level` (int) | kept, now the class level (all existing rows: 1) |
| `Xp` (int) | new, 0 (used from H2.5) |
| `Choices` (JSONB, level → option id) | new, `{}` |
| `Injuries` (int, 0–3) | new, 0 |
| `CurrentHp` (int?) | kept, now nullable: **null = full HP** (✅ Decided) |
| `Race`, `Class`, `BaseStats`, `MaxHp`, `CombatProfile` | dropped |

One migration, `ClassBasedCharacters`. Max HP is always derived (`CharacterBuild`), so it's never stored. *Why nullable HP* (✅ Decided; rejected: always a number, or storing damage taken): the migration can't run the build (it needs the catalogs), level-ups and injuries change max HP, and "full" is the common state. Every write after a battle stores a number; a rest (P6) writes null. *Alternative:* a startup fix-up that builds every character and stores its max HP. Rejected: a second code path that runs once.

#### P2. REST

- `POST /api/characters` `{ name, classId }` → a level-1 character at full HP. `PUT` changes the name only (the class never changes, Q8; choices change through level-ups and respec, H2.5).
- `CharacterDto`: id, name, classId, className, level, xp, choices, injuries, `maxHp` and `currentHp` (derived: built max HP; `currentHp` null → max), `profile` (the built `CombatProfileDto`, so the screen can show its numbers and abilities), `activeEncounterId` (P5).
- `GET /api/combat-profiles` stays for the GM's monster picker; the character picker moves to `GET /api/classes` (K1).
- `openapi.json` regenerated; `npm run codegen`.

#### P3. The character screen

- Create: name + a **class picker**: six cards (name, role, description, the level-1 numbers, abilities with their tooltips (the ability bar's helpers), trait, ley affinity, proficiencies "(from H2.3)").
- List: "Mira — Ranger 1", an HP bar (`12 / 14`), injuries as "🩹 2 (−2 max HP)", a **Rest** button (P6), and "In a battle" when `activeEncounterId` is set.
- ⚡ Quick Create Random picks a random class and name.
- `PlayerJoinComponent`'s character select reads "Mira — Ranger 1 (12/14 HP)".
- Angular CLI for any new component (class card), separate template and style files.

#### P4. Encounters from characters

- `EncounterService.StartEncounterAsync` builds each joined character's profile with `CharacterBuild` (replacing the profile-preset snapshot) and seeds live HP (`character:live:{characterId}`) from `CurrentHp` (null → max). Everyone else unchanged.
- HP is capped at the built max (a level or injury change can't start someone above it) and is at least 1 (CP14: they come back up with 1).
- Quick Battle is untouched: its party has no `Character` rows and its results go nowhere (Q13).

#### P5. One active encounter per character

`JoinSession` with a character that's a combatant in another **Active** encounter is rejected: "Mira is still in a battle in another session." `StartEncounter` re-checks (two GMs could start at once) inside the same transaction that inserts the combatants. *Why:* two battles both writing back the same character's HP would make "exactly once" meaningless.

An encounter that never ends would hold its characters forever, so the GM gets **⏹ End encounter** (`AbandonEncounter(joinCode)`, GM only): the encounter is marked `Ended` with `winningSide` `abandoned`, its Redis state is cleared, and **nothing is written back** (the battle didn't count: like losing it to a Redis restart, Q26). `EncounterEnded` carries `abandoned`, and the client's result overlay says "Battle abandoned". ✅ Decided. *Rejected:* writing the state at the moment of abandoning (a GM could abandon a lost battle to save it), and counting it as a party wipe (wipes belong to the world map, H2.4).

#### P6. A stopgap rest ✅ Decided

Until H2.4 brings resting (WM8), HP and injuries carried over would only ever go down. `POST /api/characters/{id}/rest`: full HP, no injuries, refused while the character is in an active encounter. The Rest button is on the character screen. H2.4 deletes it when the world map's rest replaces it (or keeps it behind a dev flag for testing). *Alternative:* no rest, delete and recreate characters. Rejected: it makes HP carry-over impossible to test across more than a couple of battles.

### Results, rounds and rejoin (R)

#### R1. What's written back

When an encounter ends with a winner (`party`, `enemy` or `draw`), for every combatant with a `CharacterId`, from the final Redis state:
- **Standing:** `CurrentHp` = its HP.
- **Downed, Stable or Dead:** `Injuries` + 1 (max 3), `CurrentHp` = max(1, its HP), then capped at the new max (CP14).
- Cooldowns and conditions aren't stored, so they're cleared by not existing (Q12).
- A `character_result` `GameEvent` per character: `{ characterId, hpBefore, hpAfter, injuriesBefore, injuriesAfter, status }`.

Since everything in Postgres is about to be overwritten from Redis, the write reads the **round's final state** (HP from `character:live:*`, status from the `status` hash) before `EndEncounterAsync` clears Redis.

#### R2. Exactly once: the encounter's status is the guard

`EndEncounterAsync` runs in one Postgres transaction:
1. `UPDATE Encounters SET Status = Ended, … WHERE Id = @id AND Status = Active` (`ExecuteUpdateAsync`). 0 rows → the encounter was already ended: log, return `false`, write nothing.
2. The character writes (R1) and the `encounter_ended` + `character_result` events.
3. Commit. Then Redis is cleared, as today (DB before Redis).

`RoundOrchestrator` broadcasts `EncounterEnded` only when `EndEncounterAsync` returned `true`, so it's sent once too. A crash between commit and the Redis clean-up leaves stale Redis that the next `StartEncounter` already overwrites; a crash before commit leaves the encounter Active and the characters unchanged (the battle is lost, never half-saved: Q26). *Alternative:* a separate `EncounterResult` table with a unique key on the encounter. Rejected: the status column already is that key.

#### R3. The result on the wire

`EncounterEndedPayload` gains `results: CharacterResultDto[]` (characterId, name, hpBefore, hpAfter, maxHp, injuriesGained) — empty in Quick Battle. Sent to the session group (everyone in it sees the party's results; allies are always visible, `SPRINT_3C.md` V1). The result overlay lists them: "Mira 12 / 14 HP", "Bram 1 / 21 HP — injured (−2 max HP)".

#### R4. A round is resolved once

Today nothing stops two triggers (the planning timer firing as the last player locks in, `ForceResolve` racing a lock-in, an AI auto-resolve) from both calling `ResolveAndAdvanceAsync` for the same round, which would resolve it twice. `ResolveAndAdvanceAsync` first **claims the round** in Redis: `SET encounter:{id}:resolving {round} NX EX 3600` via a new `IRedisGameState.TryClaimRoundAsync(encounterId, round)`, where `round` is the active encounter's `roundNumber`. The loser logs and returns. The key is deleted with the rest of the encounter's state. One Redis command, no Lua, testable against real Redis. This is the real need behind the old "Redis distributed locking" item (roadmap hardening table).

#### R5. Rejoin: one hub method, one snapshot

`RejoinSession(joinCode)` (any member of the session) adds the connection to the session group and its viewer group and returns an **`EncounterSnapshot`** (or null when there's no active encounter; the client then shows the lobby state as `JoinSession` would):
- the `EncounterStarted` fields (encounter id, map, combatants with positions, fog / intel settings) and the current `PlanningPhaseStarted` fields (round, rows with effective budgets, cooldowns, conditions, `apCosts`, intel), **filtered for the viewer** with the same `ViewerScope` / `PlanningViewFilter` path as the broadcasts;
- `roundPhase`, `planningTimerExpiresAt`;
- the caller's own planned queues (by combatant), and the names already locked in (own side only with fog, `SPRINT_3C.md` V8);
- `isGm`, `quickBattlePresetId`.

`JoinSession` is unchanged for first joins; the client calls `RejoinSession` when it already knows the join code.

#### R6. Rejoining mid-round (Q27)

- **Planning:** the snapshot is the live phase; the player carries on planning.
- **Resolving or between rounds:** Redis already holds the round's end state once resolution has persisted, so the snapshot shows it with no replay; the next `PlanningPhaseStarted` arrives as usual. If the rejoin lands before persistence, the client may get the `ResolutionCompleted` broadcast and play it: harmless.
- **Feed:** no history. The feed gets "— Rejoined (round n) —".
- **Ended:** null snapshot; the result isn't re-shown (the character screen shows the new HP).

#### R7. Rejoin on the client

- On joining (any path: `JoinSession`, GM connect, `StartQuickBattle`), `SessionState` saves `{ joinCode, quickBattlePresetId }` in `sessionStorage` (like the JWT); it's cleared on Leave, Return to lobby and logout.
- **On app start** with a token and a saved join code: connect and `RejoinSession`, then dispatch a new `RestoreEncounter(snapshot)` action that `EncounterState`, `MapState`, `SessionState` and `FeedState` handle (one action, so the restore is atomic and the Redux log shows it).
- **On `onreconnected`:** call `RejoinSession` too. SignalR group membership belongs to a connection, and an automatic reconnect gets a new one, so **today a reconnected client silently stops receiving broadcasts**. This fixes that.
- `game-hub.service.spec.ts` covers both paths with the fake connection.

#### R8. Redis AOF

`docker-compose.prod.yml`: `redis-server --appendonly yes --appendfsync everysec --save 60 1` (AOF on, RDB snapshots kept as a second copy). The `redis_data` volume already persists `/data`. Dev compose gets the same line for parity (the AOF file is small; see the Docker disk note in the dev memory). Losing up to a second of a battle is fine (Q26).

### All PRs (A)

#### A1. Tests

- **Rules:** `TraitTests` (always-on modifiers through `ConditionMath`, reporting apart, gates); scenarios for Last Stand (PR 1) and each hook (PR 2b: Bloodlust above / below half HP, Ambusher's +4 / +2 from hiding and nothing otherwise, Field Medic's 1-AP Stabilize in a full queue, Ley-Touched on a power-3 cell capped at 4 and nothing off a ley cell).
- **Api unit:** `TraitCatalogTests`, `ClassCatalogTests` (each validation message; the shipped files load), `CharacterBuildTests` (K3's table pins and goldens, upgrade replacement and slot order, default choices, bad choices, injuries 0–3 incl. the at-least-1 rule), `BattlePresetCatalogTests` (class presets, `class` + `profile` refused, overrides after the build), `ResolutionServiceCharacterizationTests` stay byte-for-byte for profile combatants; new pinned lines for trait wording; `EncounterServiceTests` (built profile and saved HP at start, the one-active-encounter refusal, abandon).
- **Integration:** `Redis/` round trip for the `resolving` claim key (name, type, TTL) and `TryClaimRoundAsync` racing itself; `Hub/` — two concurrent `ResolveAndAdvanceAsync` for one round resolve it once; two concurrent `EndEncounterAsync` write back once and broadcast `EncounterEnded` once; a GM + player battle whose result lands on the `Character` row (HP, an injury for a Downed character) and whose next encounter starts at that HP; `RejoinSession` at planning returns the viewer's snapshot (with fog: no unseen enemy in it); `ContractShape` entries for `EncounterSnapshot` and the new fields.
- **Client:** `RestoreEncounter` in every slice's spec; trait parts in `announcement.spec.ts`; Field Medic in `plan-validation-cases.spec.ts`; Ley-Touched in `channeling-preview.spec.ts`; `builders.ts` defaults for every new required field.
- **E2E:** `quick-battle.spec.ts` gets a class preset (PR 1: "Ranger 1" in the tracker, a Volley; PR 2b: "(+2 ambush)" or a 1-AP Stabilize); `combat-loop.spec.ts` gets a character whose HP after battle one is its HP at the start of battle two (PR 4) and a page reload mid-planning that comes back to the same round with the queue intact (PR 4).

#### A2. Docs per PR

Each PR updates `CLAUDE.md` (status paragraph, the catalogs, `CharacterBuild`, the new hub method and Redis key, the `Character` entity row, the migration count), this doc's "What changed in PR n", and `ROADMAP_STRATEGIC.md`'s H2.1 status. PR 1 adds `upgrades` to `ABILITIES.md` A2's format note and the trait reporting to `LEY_LINES.md`'s Channeling-reporting neighbour (CP's "Changes to other docs").

#### A3. Balance

No harness yet (H2.2 PR 5). Each class preset is played by hand in Quick Battle before its PR merges; numbers that change go in the class file, noted in "What changed".

---

## PR plan

| PR | Branch | Contents | Depends on |
|---|---|---|---|
| **1** | `feat/h2.1-classes-framework` | K1–K5, T1–T4, Vanguard + Ranger (K6), Classes + Veterans presets, `GET /api/classes` (no screen yet), trait tooltips, feed / card wording | — |
| **2** | `feat/h2.1-class-content` | Reaver, Rogue, Mystic, Arcanist, 26 abilities, a preset per class | 1 |
| **2b** | `feat/h2.1-trait-hooks` | T5–T8, incl. Relentless and Slippery (T6); can be split per hook | 1 (2 for the Quick Battle check) |
| **3** | `feat/h2.1-persistent-characters` | P1–P6 | 1 |
| **4** | `feat/h2.1-results-and-rejoin` | R1–R8 | 3 (only R1–R3 need it) |

PRs 2, 2b and 3 can go in any order after PR 1. PR 4's round claim (R4), rejoin (R5–R7) and AOF (R8) don't need persistent characters; only R1–R3 do. ✅ Decided: keep them together, one slice per PR, since they're the "hardening pulled into H2.1" set and share the integration tests.

**H2.2 runs alongside.** The roadmap says H2.2 "must land before class abilities are written in bulk". In H2.1 no AI-controlled combatant has class abilities (monsters keep profiles, Q7; Quick Battle parties are player-controlled), so the old rule chain is never asked to use them. ✅ Decided: **either order**. PR 2 may land before H2.2; the scoring AI then uses class abilities for free (`ENEMY_AI.md` table), and the balance harness (EA13) tunes them afterwards. `ROADMAP_STRATEGIC.md`'s sequencing note was updated to match.

---

## Contracts

| Contract | Change | PR |
|---|---|---|
| `CombatantDto`, `PlanningCombatantDto` | `traits: TraitDto[]` | 1 |
| `RollDto` (attack roll) | `traitAccuracy`, `traitDodge` | 1 |
| `AttackResult` | `traitDamage`; `ambushDamage` | 1; 2b |
| `PlanningCombatantDto` | `apCosts` (overrides only), `channelingPowerBonus` | 2b |
| `EncounterEndedPayload` | `results: CharacterResultDto[]`; `winningSide` may be `abandoned` | 4 (abandon: 3) |
| Hub method `AbandonEncounter(joinCode)` | GM only | 3 |
| Hub method `RejoinSession(joinCode)` → `EncounterSnapshot?` | new | 4 |
| REST `GET /api/classes` → `ClassSummaryDto[]` | new | 1 |
| REST `POST/PUT /api/characters`, `CharacterDto` | class-based (P2) | 3 |
| REST `POST /api/characters/{id}/rest` | new, stopgap | 3 |
| Redis `encounter:{id}:claimed_rounds` | Set of claimed round numbers (`SADD`), 1 h TTL, deleted with the encounter (was planned as the String `encounter:{id}:resolving`; see What changed in PR 4) | 4 |
| `CombatProfileValues` (JSONB) | `Traits`, `ApCostOverrides`, `ChannelingPowerBonus`, `AmbushAccuracyBonus`, `AmbushDamageBonus` (all null when unused) | 1, 2b |
| Migrations | `AddTraits` (snapshot only), `ClassBasedCharacters` | 1, 3 |
| `contracts/plan-validation-cases.json` | Field Medic rows | 2b |

`npm run contracts:hub` and `npm run codegen` after each contract change; `BROADCAST_TIMING` needs no new entry (no new broadcasts; `RejoinSession` is a call with a return value).

---

## Resolved questions (2026-12-23)

All eight chosen as recommended:

1. **K6 content split:** Vanguard + Ranger in PR 1 with the framework; Reaver, Rogue, Mystic, Arcanist in PR 2.
2. **Mass Mend II:** "can revive" dropped; Miracle is the Mystic's revive (K6).
3. **Relentless and Slippery:** real effect (Disengage costs 1 AP) in PR 2b through Field Medic's AP-cost hook (T6).
4. **HP storage:** `CurrentHp` nullable, null = full (P1).
5. **Abandoning an encounter:** writes nothing back (P5).
6. **Stopgap rest:** a Rest button on the character screen until H2.4 (P6).
7. **PR 4:** results, round claim, rejoin and AOF stay together.
8. **H2.2 ordering:** PR 2 may land before the scoring AI; roadmap wording updated.

---

## What changed in PR 1

Branch `feat/h2.1-classes-framework`: K1–K5, T1–T4, Vanguard and Ranger (K6), the **Classes** and **Veterans** Quick Battles, `GET /api/classes`, trait tooltips and wording.

**Built as planned**
- **Catalogs:** `Classes/traits.json` (`TraitCatalog`) and `Classes/classes.json` (`ClassCatalog`), loaded by `CombatProfileCatalog.FromAppDirectory()` after abilities, conditions and affinities and registered as Singletons. Startup validation names the class / trait and the field for every K1 / T1 case. Hook traits (kind 3) and world traits (kind 4) are refused with a message saying which PR brings them.
- **Upgrades (K4):** `abilities.json` entries take `"upgrades"`. `AbilityCatalog` checks the base exists and that there are no cycles, and gains `BaseOf` / `Replaces`. A profile loadout that lists an upgrade stops startup. The field is kept on the stored `AbilityValues` and never reaches Rules.
- **`CharacterBuild` (K3):** `Progression/CharacterBuild.cs`, `Build(BuildInput, ClassCatalog)`, in CP10's order. A missing choice takes the first option. A bad choice, or a level outside 1–10, throws `CharacterBuildException` naming the class and level. An upgrade takes its base's loadout slot. Injuries take max(1, ⌊max HP / 10⌋) each, at most 3. Tests pin both classes' level-1 rows and a level-10 golden profile each (`CharacterBuildTests`).
- **Always-on traits (T3):** `CombatProfile.AlwaysOn` (`TraitModifier`, `TraitGate.Always` only until PR 2b). `Traits.Conditions(profile, hp)` builds one derived `ActiveCondition` per trait, with id `trait`. The resolver reads them wherever it reads Channeling: hit chance, damage dealt, damage taken (layered conditions → Channeling → traits) and periodic damage taken.
- **Reporting (T4):** `AttackRoll.TraitAccuracy` / `TraitDodge` and `AttackOutcome.TraitDamage`. The feed adds " (−1 Last Stand)" after the damage, or " (+1 Sentinel)" after the target's name for accuracy, the same spot as high ground. When several traits contribute it says "traits". Lines without a trait don't change, and the characterization tests didn't move. In a fogged round, an unseen attacker's trait damage is cut like the rest of what the viewer doesn't know.
- **Wire:** `traits: TraitDto[]` (id, name, description) on both combatant rows. The tracker's profile-name tooltip lists them one per line, and the token tooltip names them. `announcement.ts`' `rollParts` / `damageParts` name trait parts, so the timeline's details do too.
- **Storage:** `CombatProfileValues.Traits` (`TraitValues`: id, name, description, modifiers, gate), null when none. Kind-1 traits are listed without modifiers. Migration `AddTraits` is snapshot only (29 migrations).
- **Presets (K5):** a party combatant gives `profile` or `class` (+ `level`, default 1, + `choices`), never both. `class` is refused on enemies, and `level` / `choices` without a class are refused. Single-value overrides apply after the build.

**Different from the plan**
- **Wire trait names:** `RollDto` also carries `traitAccuracyName` / `traitDodgeName`, and `AttackResult` carries `traitDamageName`, so the card and timeline name the trait ("+ 1 Sentinel") exactly as the feed does. Without them, the client would have to work out which trait applied.
- **Feed examples in T4:** the T4 examples use Steady Aim, but Steady Aim is a kind-1 trait. It's folded into ranged accuracy and is never named in the feed. Only kind-2 traits are named: in the shipped content that's Last Stand, plus whatever PR 2 / 2b add.
- **Ranger base vision / perception:** 8 / 1 instead of the CP2 sketch's 10 / 2. Keen Eyes (+2 / +1) then gives the summary table's level-1 10 / 2. The sketch counted Keen Eyes twice.
- **Veterans at level 7, not 6:** Bulwark and Volley are level-7 gains. At 6 the preset couldn't show either. Choices: Bram {2 Power Strike, 4 Battle Cry, 6 Shield Bash II}; Kestrel {2 Pinning Shot, 4 Twin Shot II, 6 Strider}. They face an Ogre (Brute) and four goblins (14 HP, Dodge 11; two with Twin Shot).
- **Classes preset:** Vanguard 1 and Ranger 1 against three Grunts, not a copy of Skirmish's goblins.
- **Content numbers picked while writing the files** (CP gives no number for these; tune them in Quick Battle):
  - Bulwark: 2 AP, cooldown 3, Fortified for 1 round on self and allies within 1. Bulwark II: within 2, 2 rounds.
  - Pinning Shot: 3 AP, cooldown 2, range 8, Slowed 1 round on a hit.
  - Volley: 4 AP, cooldown 3, 3 targets within 8. Volley II: 4 targets.
  - Aimed Shot: 3 AP, range 10.
  - Shield Bash II: d8, cooldown 2. Intercept II: cooldown 1. Mark II: range 10, 2 rounds.
- **Stand-ins:** Sentinel (+1 melee accuracy) and Deadeye (+1 ranged accuracy) ship as kind 1. `standIn` is only on `GET /api/classes` (`ClassTraitDto.standIn`), for the class picker in PR 3. The encounter tooltips show the description, which already says "(Later: …)".
- **Garrote** (K6 content check) belongs to PR 2.

**Tests**
- Rules: `TraitTests` and two scenarios (`trait-last-stand-damage-taken`, `trait-stacks-with-conditions`). Scenario combatants take `traits`, and the event log adds the trait suffixes (`Scenarios/README.md`).
- Api unit tests:
  - `TraitCatalogTests`, `ClassCatalogTests`, `CharacterBuildTests`.
  - Upgrade checks in `AbilityCatalogTests`.
  - Class combatants in `BattlePresetCatalogTests`.
  - `ResolutionServiceTraitTests`, which pins "Goblin strikes Bram for 4 damage (-1 Last Stand) (HP: …)" and "Bram strikes Goblin (+1 Sentinel) for 3 damage …".
- Integration: `QuickBattleHubTests.A_class_combatant_carries_its_traits_and_their_share_over_the_wire`, with the `it-classes` preset. Traits round-trip through Postgres and arrive on the planning rows and the attack.
- Client: the trait parts on the card, the trait tooltip helpers, and traits kept by `EncounterState`.
- E2E (`quick-battle.spec.ts`):
  - **Classes:** "Ranger 1" / "Vanguard 1" in the tracker, with trait tooltips.
  - **Veterans:** Kestrel walks in and Volleys three enemies.

---

## What changed in PR 2

Branch `feat/h2.1-class-content`: the Reaver, Rogue, Mystic and Arcanist, their 26 new abilities and 16 new traits, and a Quick Battle per class.

**Built as planned**
- **Classes:** all four in `Classes/classes.json`, each with every level 2–10 from CP's tables. Level-1 rows match CP's summary table, pinned by `CharacterBuildTests` along with a level-10 golden profile per class.
- **Abilities (26):**
  - Reaver: Power Strike II, Charge II, Sunder, Rampage, Rampage II, Cleave II.
  - Rogue: Envenom II, Backstab, Garrote, Vanish, Vanish II, Shadowstep (Dash II).
  - Mystic: Ward, Ward II, Mend II, Haste II, Mass Mend, Mass Mend II, Miracle.
  - Arcanist: Firebolt II, Frost Lance (`water`), Arc and Arc II (`wind`), Ley Burst II, Hex II, Firestorm (`flame`).
- **Traits:** kind 1 and 2 traits and stand-ins as in CP. Relentless (+1 move) and Slippery (+1 Dodge) ship as stand-ins until PR 2b gives them their Disengage hook (T6). Executioner and Assassin (+2 melee damage) are kind 2, so the feed names them. Lifeline (+1 Dodge) and Wellspring (+1 AP) are kind 1. Tend Wounds is in the Mystic's `worldTraits`.
- **Content checks (K6):** Mass Mend II doesn't revive. Garrote uses Stunned with duration 0, which the condition copy accepts (Shield Bash already did).
- **Presets:** **Class: Vanguard**, **Ranger**, **Reaver**, **Rogue**, **Mystic** and **Arcanist** (orders 17–22) replace **Classes**; **Veterans** moves to 23. Each pairs the class at level 1 with a partner:
  - Vanguard: next to Kestrel, so Intercept has someone to cover.
  - Ranger: the goblins start inside Twin Shot's and Mark's range.
  - Reaver: the goblins start within Charge's run.
  - Rogue: Woods map with fog, Wren starting Hidden by the hedge gap, as in Lurkers.
  - Mystic: both allies start hurt, within Mend's range.
  - Arcanist: Wellspring map, Ash next to the power-3 heart.

**Different from the plan**
- **Signature traits before PR 2b:** Bloodlust, Ambusher, Field Medic and Ley-Touched are `"comingSoon": true` traits. That's a new trait shape with no kind (kind 0): it's listed on the profile, so the tooltips show it, and it does nothing. The catalog refuses `comingSoon` together with an effect or with `standIn`. The description itself ends "(Coming soon.)", in every build, instead of the client adding it in dev builds only. `ClassTraitDto` gains `comingSoon` for PR 3's class picker. PR 2b swaps the flag for each trait's `hook`.
- **Rampage is an `auto` ability with a move to a cell.** The catalog used to allow a move to a cell only on a `self` ability. The resolver already found an auto ability's targets after the tick's movement, and the client already sent cell abilities down Dash's flow, so the only change is that catalog check. It's pinned by a scenario (`ability-rampage-moves-then-hits-adjacent`) and shared plan-validation cases.
- **Vanish** is a `self` move to a cell followed by `hide`, which needed no change (scenario `ability-vanish-moves-then-hides`). The enemy AI's Hide choice skips abilities that need a cell, so a monster given Vanish wouldn't plan it without one.
- **Miracle heals d10 + 6, not 3d6:** damage and heal dice are a single die (`DamageDie`). The averages are close (11.5 against 10.5).
- **Mystic level 8** offers two options (Stoneskin, Lifeline) until Cleanse's `remove_condition` effect exists (K2).
- **Content numbers picked while writing the files** (CP gives no number for these; tune them in Quick Battle):
  - Sunder: 3 AP, cooldown 2, Exposed 1 round on a hit.
  - Rampage: 4 AP, cooldown 3, weapon die. Rampage II: 3 cells, +2.
  - Backstab: 3 AP, cooldown 3. Garrote: 3 AP, cooldown 3.
  - Vanish: 2 AP, cooldown 3, off the movement budget. Envenom II: Poisoned for 3 more rounds.
  - Ward: 2 AP, cooldown 3, range 3, Fortified for 1 round (allies only, not self). Ward II: 2 rounds.
  - Mass Mend: 3 AP, cooldown 3, self and allies within 2, d4 + 2. Miracle: 3 AP, cooldown 5, range 3.
  - Frost Lance: 3 AP, cooldown 2, range 8, d6, Slowed 1 round. Arc: 3 AP, cooldown 2, range 6.
  - Firestorm: 4 AP, cooldown 4, d8 on every enemy within 2 (ranged roll), Burning 1 round.

**Tests**
- Rules: the Rampage and Vanish scenarios.
- Api unit tests:
  - `CharacterBuildTests`: level-1 rows and level-10 goldens for the four classes. Every option of every level builds at level 10.
  - `ClassCatalogTests`: six classes, each ley affinity in exactly one class, the Mystic's world trait.
  - `TraitCatalogTests`: the coming-soon traits, and the new validation messages.
  - `BattlePresetCatalogTests`: each class preset leads with its class at level 1, and the Rogue starts Hidden.
- Shared: three Rampage rows in `contracts/plan-validation-cases.json`.
- E2E (`quick-battle.spec.ts`):
  - **Class: Vanguard** replaces the Classes test.
  - **Class: Rogue:** "Rogue 1" starts Hidden, and Ambusher's tooltip says "(Coming soon.)".
- Balance (A3): each preset was started and played for one round. Tuning by hand in Quick Battle is still to do.

## What changed in PR 2b

Branch `feat/h2.1-trait-hooks`: the four signature trait hooks (T5–T8), plus Relentless and Slippery's real effect (T6).

**Built as planned**
- **Hooks are profile values (T5).** `CombatProfile` gains `ApCostOverrides` (action type → AP), `ChannelingPowerBonus`, `AmbushAccuracyBonus` and `AmbushDamageBonus`. Each defaults to a value that changes nothing, and the engine never sees a trait name.
  - `RulesConfig.ApCost(type, profile)` is the only place the overrides are read. `PlanValidator`, the resolver's AP cut and `EnemyAi` (Disengage and the walk's AP) all go through it.
  - `Channeling.PowerFor(cell, ability, profile)` / `WithBonus` add the bonus only while Channeling (power 1+), capped at 4. It covers affinities, aspect-tagged abilities, `channeled` effects, cooldown cuts and budgets (`WithBudget`).
  - The ambush adds `AmbushAccuracyBonus` to `AttackRoll.AmbushAccuracy` ("(+4 ambush)"). The new `AttackOutcome.AmbushDamage` goes into the damage before the multiplier and damage taken, and the feed shows it after the damage: "(+2 ambush)".
  - `TraitGate.BelowHalfHp` (HP × 2 < max HP) is read by `Traits.Conditions`.
- **Traits:** `traits.json` gains `gate` (with `modifiers`) and `hook` (kind 3: `apCosts`, `channelingPowerBonus`, `ambushAccuracy`, `ambushDamage`). `TraitCatalog` validates both:
  - `apCosts` keys must be basic wire types, never `ability`, from 0 to 10 AP.
  - The bonuses have ranges, and a hook must set something.
  - A hook can't be a `standIn`, and `gate` is only allowed with `modifiers`.
- **The six traits:**
  - Bloodlust: kind 2, +2 melee damage, gate `below_half_hp`.
  - Ambusher: hook, +2 / +2.
  - Field Medic: hook, `stabilize` 1.
  - Ley-Touched: hook, +1.
  - Relentless and Slippery: hook, `disengage` 1. Their stand-ins (+1 move, +1 Dodge) are gone.
  - No shipped trait is `comingSoon` any more. The shape stays for later hooks.
- **`CharacterBuild`** folds hooks into the snapshot: AP costs take the lowest per type, bonuses add up, and nothing is stored when unused. `CombatProfileValues` gains `ApCosts` (a list of `{ type, ap }`, since EF's owned JSON has no dictionary), `ChannelingPowerBonus`, `AmbushAccuracyBonus` and `AmbushDamageBonus`. Migration `AddTraitHooks` changes the model snapshot only.
- **Wire:**
  - `PlanningCombatantDto.apCosts` holds only the overrides; the client merges it over the phase's table with `plan-queue.ts` `costsFor`, everywhere a combatant's AP is checked (grid, action bar, ability bar, GM planner, highlights).
  - `PlanningCombatantDto.channelingPowerBonus` goes into every `rules/channeling-preview.ts` function: `powerFor`, `withBonus`, the action bar line, budget notes, the playback chip and cell tooltips.
  - `AttackResult.ambushDamage` is named on the centre card ("+ 2 ambush") and in the round timeline's details.
  - The Disengage toggle and the Stabilize hint show the character's own cost.

**Different from the plan**
- **The fog filter** blanks `ambushDamage` along with the other bonuses when the attacker is unseen or the target is in the fog, as it does `traitDamage`.
- **E2E:** the Class: Rogue test now checks Ambusher's real description (no "(Coming soon.)"). There's no "(+2 ambush)" check in the browser. It's pinned by the scenarios and by a `ResolutionServiceTests` feed-line test ("Wren strikes Goblin (+4 ambush) for 5 damage (+2 ambush) (HP: 20 → 15)"). A seeded-dice ambush would need a preset whose first round reliably opens with an adjacent Hidden attacker.
- **Goldens:** Rogue 10's Dodge is 15 (Slippery no longer adds +1). Reaver 10's always-on traits are Bloodlust (gated) and Executioner.

**Tests**
- Rules scenarios:
  - `trait-bloodlust-below-half-hp`: 9/20 HP gets +2, 10/20 gets nothing.
  - `trait-ambusher-from-hiding` / `-not-hidden`.
  - `trait-field-medic-stabilize-1-ap`.
  - `trait-relentless-disengage-1-ap`.
  - `trait-ley-touched-power-bonus`: +4 on the heart, nothing off it.
- Rules unit tests:
  - `LeyFieldTests`: the bonus is capped at 4 and raises the budgets.
  - `TraitTests`: the gate, and an override changes only its own action type.
- Shared `contracts/plan-validation-cases.json`: three rows (a case's `apCosts`) for a 1-AP Stabilize, a 1-AP Disengage, and an override that leaves other actions alone.
- Api tests:
  - `TraitCatalogTests`: the hook and gate validation messages, and the shipped hooks.
  - `CharacterBuildTests`: the goldens, plus hook values per class.
  - `CombatantDtosTests`: planning rows.
  - The Ambusher feed line.
- Client specs: `costsFor`, `withBonus` and the previews, the ambush damage part, and planning rows in `EncounterState`.

## What changed in PR 3

Branch `feat/h2.1-persistent-characters`: P1–P6. Characters are a class at a level, built by `CharacterBuild`, carrying their HP and injuries; one active encounter each; the GM's ⏹ End encounter; a stopgap Rest.

**Built as planned**
- **Storage (P1):** `Character` is `ClassId`, `Level`, `Xp`, `Choices` (a `jsonb` object, level → option id, through a value converter since EF's owned JSON has no dictionary), `Injuries` and a nullable `CurrentHp` (null = full). `Race`, `Class`, `BaseStats`, `MaxHp` and `CombatProfile` are gone. Migration `ClassBasedCharacters` (31 migrations) maps existing rows by CP11 (bruiser → reaver, skirmisher → vanguard, scout → ranger, anything else → vanguard), level 1, full HP. It was checked against a real Postgres with old rows.
- **REST (P2):**
  - `POST /api/characters` `{ name, classId }` makes a level-1 character; an unknown class is a 400.
  - `PUT` takes `{ name }` only.
  - `CharacterDto`: id, name, classId, className, level, xp, choices, injuries, `maxHp`, `currentHp` (null → max), the built `profile`, `traits`, `activeEncounterId`.
- **Character screen (P3):**
  - The list reads "Mira — Ranger 1", with an HP bar, "🩹 2 (−2 max HP)", "⚔ In a battle" and a 🏕 Rest button. Rest shows only when it would help, and is greyed out mid-battle.
  - Create takes a name plus a class picker: six `ClassCardComponent` cards with the level-1 numbers, abilities (with tooltips), traits, ley affinity and "Proficiencies: … (from H2.3)".
  - The detail view renames and deletes.
  - ⚡ Quick Create Random picks a random class.
  - The join select reads "Mira — Ranger 1 (12/14 HP)".
  - The wording is in `character-format.ts` (pure); `ClassCatalogService` serves `GET /api/classes`.
- **Encounters from characters (P4):** `StartEncounterAsync` builds each character with `CharacterBuild.For` and seeds live HP with `CharacterBuild.CurrentHp` (null → max, capped at the built max, at least 1). A row that can't be built stops the start: "Odd can't fight: Ranger 2: level 2 doesn't offer …". Quick Battle is unchanged.
- **One active encounter (P5):**
  - `JoinSession` with a character fighting in another session's active encounter is refused: "Mira is still in a battle in another session." Rejoining the same session's battle is allowed.
  - `StartEncounter` re-checks inside a Serializable transaction with the insert (relational databases only; the in-memory test database has none). A Postgres serialization failure becomes "Another battle took one of these characters just now. Try again." *(Replaced in `fix/concurrent-battle-start`: Serializable also refused unrelated battles, so the characters' rows are locked instead.)*
  - **⏹ End encounter** (`AbandonEncounter(joinCode)`, GM only) marks the session's active encounter Ended with `encounter_ended` `{ winningSide: "abandoned" }`. It cancels the planning timer, clears Redis, writes nothing back, and broadcasts `EncounterEnded` with `abandoned`. The overlay says "Battle abandoned … It doesn't count: nothing carries over", and the feed says "— Battle abandoned in round n —". The button is in the GM's planning bar under ⚡ Force Resolve, behind a confirm.
- **Stopgap rest (P6):** `POST /api/characters/{id}/rest` gives full HP and no injuries. It's a 409 while the character is in an active encounter.

**Different from the plan**
- **Abandoning reads Postgres**, not Redis: an encounter whose live state was lost (a Redis restart) can still be ended.
- **A round resolving while the GM abandons:** `RoundOrchestrator` checks after playback that the session's active encounter is still this one. If not, it neither ends the encounter nor opens the next round. `EndEncounterAsync` also returns early for an encounter that has already ended. PR 4 makes that guard atomic (R2).
- **`JoinSession` and `StartEncounter` now turn a `GameActionException` into a `HubException`**, like `StartQuickBattle` does, so the caller sees the server's reason instead of SignalR's generic error. The client's `hubErrorMessage` strips SignalR's prefix.
- **Deleting characters:**
  - `EncounterCombatants.CharacterId` is now `ON DELETE SET NULL` (it was Restrict). Before, any character that had ever fought couldn't be deleted. Past combatant rows keep their name.
  - Deleting a character in an active encounter is a 409.
- **`CharacterDto.uninjuredMaxHp`** (not in P2) lets the screen say what the injuries cost.
- **Names** must be 1–40 characters.

**Tests**
- Api unit tests:
  - `EncounterServiceTests`: built profile and saved HP at the start, HP capped at the max and at least 1, a character busy elsewhere, a row that can't be built, abandon (nothing written back, Redis cleared), GM only, and `EndEncounter` after an abandon.
  - `RoundOrchestratorTests`: an abandon during playback.
- Integration: `CharacterHubTests`:
  - REST create / rename / unknown class.
  - A Ranger built into a GM encounter at saved HP 5, with traits on the wire.
  - Joining another session refused; rest and delete refused mid-battle.
  - A player's `AbandonEncounter` rejected; the GM's broadcasts `abandoned` and clears Redis.
  - HP unchanged afterwards, the join allowed again, then a rest.
  - `FogHubTests` / `IntelHubTests` create Mystics (vision 8, like the old Skirmisher).
- Client specs: `character-format`, `ClassCardComponent`, `CharacterComponent` (create by class, Rest from the list, in a battle, a refused rest), `ClassCatalogService`, the abandoned overlay and feed line, `abandonEncounter` and `hubErrorMessage` in `game-hub.service.spec.ts`, and the grid's End encounter confirm.
- E2E (`combat-loop.spec.ts`): **Characters**. The player creates a Ranger with the class picker, joins as "Ranger 1 (n/n HP)", and fights as "Ranger 1". The GM ends the battle ("Battle abandoned" on both screens), and the character is free again at full HP. `playerCreateCharacter` / `playerJoinSession` read the new list and option text.

## What changed in PR 4

Branch `feat/h2.1-results-and-rejoin`: R1–R8. A battle's result is written back to its characters exactly once, a round is resolved once whatever triggers it, a player who reloads or loses their connection gets back into the battle, and Redis keeps an append-only file.

**Built as planned**
- **Results (R1):** `EncounterService.EndEncounterAsync` reads each character's final HP (`character:live:*`) and status before anything is cleared.
  - Standing: `CurrentHp` = its HP.
  - Downed, Stable or Dead: an injury (at most 3), and `CurrentHp` = max(1, HP), capped at the new max.
  - The maths is in `Progression/BattleResult.cs` (pure). Each character gets a `character_result` event (`characterId`, `hpBefore`, `hpAfter`, `injuriesBefore`, `injuriesAfter`, `status`).
- **Exactly once (R2):** one Postgres transaction.
  - `UPDATE Encounters SET Status = Ended … WHERE Id = @id AND Status = Active` (`ExecuteUpdateAsync`). 0 rows: nothing is written and the method returns null.
  - Then the write-back and the events, the commit, and Redis is cleared after it.
  - `RoundOrchestrator` broadcasts `EncounterEnded` only when it got results back. The GM's ⏹ End encounter goes through the same guard, so a round ending the battle and an abandon at the same moment end it once. The loser of that race is told "There's no battle to end."
- **On the wire (R3):** `EncounterEndedPayload.results` (`CharacterResultDto`: characterId, name, hpBefore, hpAfter, maxHp, injuriesGained, plus `maxHpLost`). It's empty in Quick Battle and when the battle is abandoned. The result overlay lists "Mira 12 / 14 HP" and "Bram 1 / 19 HP — injured (−2 max HP)".
- **A round is resolved once (R4):** `ResolveAndAdvanceAsync` first checks that the session's encounter is still planning, then claims the round (`IRedisGameState.TryClaimRoundAsync`). The loser logs and returns before cancelling the timer or broadcasting anything.
- **Rejoin (R5–R7):** hub method `RejoinSession(joinCode)`, for any member of the session's campaign. It adds the connection to the session group and its viewer group and returns a `RejoinSessionResult`, whose `encounter` is the `EncounterSnapshot`:
  - the `EncounterStarted` and current `PlanningPhaseStarted` fields, built by the broadcasts' own mapping and filtered by `ViewerScope` / `PlanningViewFilter` (with fog, no enemy the viewer doesn't see);
  - the round phase and the timer (`planningTimerExpiresAt`; the planning payload's duration is what's left);
  - the caller's own queues: their characters, and the GM's manual monsters;
  - who has locked in (with fog, a player only hears their own side).
  - Built by `RejoinService`. Rejoining between rounds shows the round's end with no replay. The feed adds "— Rejoined (round n) —".
- **Rejoin on the client (R7):** joining (`JoinSession`, the GM's connect, a Quick Battle) saves `{ joinCode, quickBattlePresetId }` in `sessionStorage` (`state/session/saved-session.ts`). Leave, Return to lobby (`ForgetSession`) and logout clear it.
  - On app start with a token, an app initializer calls `GameHubService.restoreSession()`: connect, `RejoinSession`, then one `RestoreEncounter(result)`, which `SessionState`, `EncounterState`, `MapState` and `FeedState` handle.
  - `onreconnected` calls it too, so a reconnected connection is back in its groups.
  - A Quick Battle with no battle left, or a session the server refuses, is forgotten. A dropped connection keeps it for the next try.
- **Redis AOF (R8):** `docker-compose.prod.yml` and `docker-compose.yml` run `redis-server --appendonly yes --appendfsync everysec --save 60 1`.

**Different from the plan**
- **The claim is a set, not `SET NX`.** `SET encounter:{id}:resolving {round} NX` fails for round 2 while round 1's key still exists. It would need deleting between rounds, and that reopens the race the claim is there to close. Instead, `SADD encounter:{id}:claimed_rounds {round}` (one atomic command, true for the first caller only), with a 1-hour TTL, deleted with the encounter.
  - The claim is only tried while the active encounter is `planning`. Once resolution has persisted, the phase is `between_rounds` and the round number is already the next one's, so a late trigger can't claim the next round.
- **`RejoinSession` returns a `RejoinSessionResult`**, not a bare `EncounterSnapshot?`. With no battle on, a reloaded page still needs the session: the campaign and session ids, `isGm`, who's connected and the Quick Battle preset. So these sit on the result, and the snapshot is its `encounter` (null in the lobby). `isGm` is false in a Quick Battle, whose screen is the player view.
- **`ActiveEncounterEntry.quickBattlePresetId`** (Redis): the server didn't know a Quick Battle's preset, and the rejoin snapshot needs it.
- **`CharacterResultDto.maxHpLost`** lets the overlay say what the injury cost without recomputing the build.
- **Dev compose:** `docker-compose.override.yml` still runs a small in-memory dev Redis (`--save "" --appendonly no`, no volume). That's deliberate for the dev disk (see the dev notes), so only the base file has AOF. Production has no override.
- **`EndEncounterAsync` returns the results** (null when already ended), not a bool.

**Tests**
- Api unit tests:
  - `EncounterServiceTests`:
    - a standing character's HP written back;
    - Downed / Stable / Dead each gain an injury and 1 HP;
    - injuries stop at 3, and HP is capped at the new max;
    - ending twice writes back once.
  - `RoundOrchestratorTests`:
    - an already-claimed round isn't resolved;
    - a round already between rounds isn't claimed;
    - an encounter already ended isn't announced again;
    - the results go out with `EncounterEnded`.
- Integration:
  - `Redis/RedisRoundClaimTests`: the set, its TTL, 20 racing claims with one winner, and clearing.
  - `Hub/ResultsAndRejoinHubTests`:
    - a GM + two players battle whose results land on the rows (Mira's HP; Bram Downed: 1 HP and an injury) and whose next encounter starts at them;
    - a round ending the battle racing the GM's abandon ends it once (either way round);
    - two concurrent `EndEncounterAsync` write back once;
    - two concurrent `ResolveAndAdvanceAsync` resolve round 1 once;
    - a fogged `RejoinSession` at planning has no unseen enemy anywhere in its JSON, matches the client contract, carries the queue, and puts the new connection back in the groups;
    - the GM's rejoin sees everything;
    - a Quick Battle rejoin carries its preset;
    - a stranger is refused.
  - `HubClient.ReconnectAsync` opens a second connection as the same user.
- Client specs:
  - `RestoreEncounter` in all four slices' specs.
  - The saved session in `session.state.spec.ts`.
  - `restoreSession` on start, on reconnect, for a finished Quick Battle, a GM's lobby, a refusal and a dropped connection in `game-hub.service.spec.ts`.
  - The result lines and Return to lobby forgetting the session in `encounter-result.component.spec.ts`.
  - Builders `makeCharacterResult`, `makeSnapshot` and `makeRejoinResult`.
- E2E (`combat-loop.spec.ts`): **Characters: a reload mid-planning rejoins the round, and HP carries into the next battle**.
  - A Ranger queues a move, the page reloads, and it's back at round 1 with the move queued and "— Rejoined (round 1) —". Its lock-in still reaches the GM.
  - The Ranger and the GM's goblin shoot it out. The HP on the result overlay is the HP on the character screen and in the next battle's tracker.

