# Strategic Roadmap

> **Purpose:** The high-level plan: what to build next, in what order, and why. It does not contain implementation details; those go in the design doc and sprint doc for each slice.
>
> **History:** Horizon 1 (Phases 3A–3C: simultaneous resolution, abilities, conditions, reactions, maps and terrain, fog of war and hidden enemies) is complete. Its roadmap, with the data contracts as built and the design decisions log up to 2026-12-22, is archived at `docs/archive/ROADMAP_HORIZON1.md`. `CLAUDE.md` describes the system as it stands.
>
> **Design philosophy:** `docs/design/GAME_DESIGN.md`. Locked mechanics: `DESIGN_SPIKE.md`, `TICK_RESOLUTION.md`, `ABILITIES.md`, `DEFEAT_AND_INCAPACITATION.md`, `ELEVATION.md`, `LEY_LINES.md` (all in `docs/design/`).

Status: ✅ Done · 🔄 In Progress · ⬜ Not Started

---

## Change of Direction (2026-12-22)

1. **Classes are a key part of how characters progress.** This reverses "abilities over classes" (`GAME_DESIGN.md`, Horizon 1 decisions log). A character's class decides its starting combat values, how they grow, and which abilities it can learn.
2. **Horizon 2 starts now.** Next: characters that persist between battles, items found in the world and carried in an inventory, and a world map that links several battle maps. These come before the unbuilt Horizon 1 phases (3D adaptive encounters, 4 feature depth, 5 hardening).
3. **Enemy AI: design first, restructure early, add intelligence late.** The AI's structure is settled before class abilities multiply. The smarter behaviour tiers wait until classes and items exist, since those decide what smart play looks like.
4. **Hardening becomes a backlog driven by playtesting.** Only the items that persistence makes necessary are pulled forward.

---

## Guiding Principles for Horizon 2

- **The rules engine stays as it is.** `RpgGame.Rules` keeps taking a resolved `CombatProfile` per combatant. Classes, levels and equipment are an Api-layer function, *character build → `CombatProfileValues`*, run when an encounter starts, and the result is snapshotted on the combatant as now. Monsters keep hand-authored profiles.
- **Battles stay disposable; the outcome is what lasts.** Live battle state stays in Redis. When an encounter ends, its result is written to Postgres exactly once (HP, who fell, charges used, XP, loot). The world map, party, inventory and progression live in Postgres.
- **Catalogs stay JSON files.** Classes, items, world maps and encounter definitions follow the pattern of profiles, abilities, conditions and maps: validated at startup, snapshotted where used.
- **Items reuse existing models.** Equipment changes profile values using the condition modifier vocabulary. Consumables and item powers are abilities with charges.
- **Quick Battle stays the test harness.** Presets also accept a class and level, so every Horizon 2 change can still be tried in one click.
- **One slice per PR**, as before.

---

## Phase H2 — Connected Battles

*Goal: a party of persistent, class-based characters travels a world map, fights on its battle maps, finds items and levels up, with all of it saved between sessions.*

### ✅ Slice H2.0 — Design Docs

Docs only, no code. Each doc ends with locked decisions, as `ABILITIES.md` and the sprint docs do. They start from the Horizon 2 decisions below (Q1–Q27) and settle the details.

- ✅ `docs/design/CLASSES_AND_PROGRESSION.md` (locked 2026-12-22): what a class is, how the stats question is answered, levels, ability choices, XP.
- ✅ `docs/design/ITEMS.md` (locked 2026-12-22): equipment slots and modifiers, consumables as charged abilities, inventory, where loot comes from.
- ✅ `docs/design/WORLD_MAP.md` (locked 2026-12-22): world map shape, nodes, travel, the party and campaign state, how encounters are defined and scaled, what happens after a battle (rest, defeat, death), and what a **retreat** costs (a party that all escapes, `ENEMY_AI.md` EA14: the node stays uncleared? the haul? Downed allies left behind?).
- ✅ `docs/design/ENEMY_AI.md` (locked 2026-12-22): the AI's architecture, how behaviour tiers are expressed, and for each planned feature (classes, items, AoE, doors and dynamic environments, rival parties, world-map scaling) how it reaches the AI.

Also revisit: `DEFEAT_AND_INCAPACITATION.md` (what Downed / Dead means after a battle), `ABILITIES.md` A2 (loadouts come from class + level + choices + items instead of the profile), `LEY_LINES.md` §11 and the deferred internal magic sources in `MAGIC_SYSTEM.md` (whether classes carry ley affinities or a magic source).

### ✅ Slice H2.1 — Persistent Characters & Classes (done: PRs 1, 2, 2b, 3 and 4)

Characters are built from a class at a level instead of picking a combat profile. Class catalog (JSON), with the first set of classes drawn from today's profiles. `Character` gains class, level and ability choices; its unused D&D fields go. A character's battle result is written back when an encounter ends. Quick Battle presets accept `class` + `level`. Sprint doc: `SPRINT_H2_1.md` (locked 2026-12-23). Planned as PRs 1, 2, 2b, 3 and 4 in `CLASSES_AND_PROGRESSION.md` (Slicing): classes playable in Quick Battle first, then the six classes' content, the signature trait hooks, persistent characters, and results saved once.

**Status (2026-12-23):** PR 1 (`feat/h2.1-classes-framework`) is done:
- the class and trait catalogs, `CharacterBuild` and ability upgrades;
- always-on traits in Rules, reported by name;
- Vanguard and Ranger, complete to level 10;
- the **Classes** and **Veterans** Quick Battles and `GET /api/classes`.

Next: PR 2 (the other four classes), PR 2b (trait hooks) and PR 3 (persistent characters), in any order.

Pulled in from hardening, because losing persistent progress isn't acceptable:
- **The result is saved once.** Resolving or ending an encounter twice (timer racing a lock-in, a retry) never writes results twice. This is the real need behind the "Redis distributed locking" item.
- **Rejoin an active encounter** after a page refresh or dropped connection, at planning (Q27).
- **Redis persistence (AOF)** turned on in production.

### ⬜ Slice H2.2 — Enemy AI Restructure

*(2026-12-25: PR 3a, the Escape action and party retreats, is done; the AI PRs 1, 2, 3b, 4 and 5 are not started.)* `EnemyAi` becomes a scoring AI with the same behaviour as today: it generates candidate action queues from each combatant's ability data and scores them by weighted considerations (expected damage, kill chance, healing, condition value, position: ley, height, sight, threat). The existing scenario tests and `EnemyAiTests` pin current behaviour. Behaviour tiers become weight profiles. Fleeing at low HP (the Tier 1 behaviour) comes with it, with an **Escape** action off the map edge that any combatant can use (a party that all escapes has retreated). Enemies respect fog (their team's sight and memory), and an AI-vs-AI balance harness reports win rates for tuning classes and items. Six PRs (EA12's five, with Escape split out as PR 3a). Sprint doc: `SPRINT_H2_2.md` (locked 2026-12-23).

Why now: class abilities will multiply the abilities in play. Under the current rule chain each new ability is another branch. Under scoring, an ability built from existing effect types needs no AI change, and a new mechanic adds one consideration.

### 🔄 Slice H2.2b — Battle Reports (PRs 1–3 done)

Every battle leaves a saved report: damage, hit and dodge rates, dice, AP use and which modifiers mattered, per combatant. Shown when the battle ends and in a list of past battles, with short feedback on each character's choices. The AI-vs-AI harness uses the same numbers, which is the groundwork for a challenge rating. Four PRs: PR 1 (stats and saving) goes before H2.2, PRs 2–3 (screens, insights) alongside it, PR 4 (difficulty) after its harness. Sprint doc: `SPRINT_H2_2B.md` (locked 2026-12-24).

### ⬜ Slice H2.3 — Items & Inventory

Item catalog (JSON). Equipment slots change profile values. Consumables are charged abilities, using AP like any ability. Charges used in battle are written back. Per-character (or party) inventory in Postgres. Equip and unequip outside battle. Victory loot.

### ⬜ Slice H2.3b — Items on the Battlefield

Items lying on battle cells (placed by the map file or encounter definition) and enemy drops (an enemy's carried items land on its cell when it falls). A **Pick Up** action (AP cost to decide) moves an item into the character's quick-use slots or the party's loot for the battle; per-player vision applies (you only see items in cells you see). The AI may grab items too (via an `ENEMY_AI.md` consideration). This is the first interactive battlefield object, so it sets the pattern doors and levers reuse later. It can follow H2.4 if the world map is wanted sooner.

### ⬜ Slice H2.4 — World Map

A world map file: a graph of nodes, where each battle node points at a map file plus an encounter definition (built from today's battle presets). A campaign tracks the party's node, cleared nodes (they stay cleared), revealed nodes and loot taken. Nodes past the next step are hidden until reached or scouted. Node types: battle (fixed, hand-tuned encounters), town (free rest, shop, respec), safe camp (one free rest), chest, event (text choices with class requirements) and shop (currency). Resting anywhere else costs a ration. Travel between nodes; entering a battle node starts its encounter with the party's persistent characters, and the outcome (victory, wipe or retreat) comes back to the world map. Four PRs, in `WORLD_MAP.md` (Slicing); the first map is The Greywood March.

### ⬜ Slice H2.5 — Experience & Level-Up

XP from battles, level-ups that apply the class's growth and offer its ability choices. This needs the multi-battle loop from H2.4 to be worth testing.

---

## Later

Order to be decided after Phase H2 is playable. Each item keeps its Horizon 1 description in the archive unless noted.

- **Enemy AI tiers 2–3** (archive 3D.2–3D.3): tactical and strategic behaviour as weight profiles and group coordination on the H2.2 structure, tuned against real classes and items.
- **AoE abilities & spatial targeting** (archive 4.1).
- **Doors, interactive objects & dynamic environments** (archive 3D.4), building on H2.3b's battlefield items.
- **Reinforcements & encounter triggers** (archive 4.4); these may fit naturally into world-map encounter definitions.
- **GM manual overrides** (archive 4.3); persistent data makes GM correction tools (HP, inventory, conditions) more useful.
- **Social encounters & exploration**: the rest of Horizon 2 as `GAME_DESIGN.md` describes it.
- **Horizon 3**: campaign arcs, world state, crafting, downtime, internal magic sources.

---

## Hardening Backlog

Not a phase. Items move into a slice when playtesting shows they're needed, and each gets defined properly then.

| Item | Status |
|---|---|
| Save each encounter result exactly once | Done in H2.1 PR 4 (the encounter's status guards the write; a round is claimed once in Redis) |
| Rejoin an active encounter | Done in H2.1 PR 4 (`RejoinSession`, on reload and on reconnect) |
| Redis persistence (AOF) in production | Done in H2.1 PR 4 |
| Auth audit of GM-only hub methods | Waiting; more important once persistent data is shared between players |
| Load testing (5–10 concurrent connections) | Waiting for real multiplayer sessions |
| Resolution edge-case sweeps (mutual kills, collisions, corridors, corner sight lines, AoE through fog) | Waiting; add scenario tests as playtests find cases |
| Client rendering performance on the largest maps | Waiting for a measured problem |

---

## Suggested Sequencing

```
Done    Horizon 1: 3A → 3B → 3M → 3C   (docs/archive/ROADMAP_HORIZON1.md)
Next    H2.0 Design docs (classes & progression, items, world map, enemy AI) + open decisions below
        H2.1 Persistent characters & classes (+ save-once, rejoin, Redis AOF)
        H2.2 Enemy AI restructure (scoring, same behaviour, fleeing)
        H2.3 Items & inventory
        H2.3b Items on the battlefield (cell pickups, enemy drops)
        H2.4 World map
        H2.5 Experience & level-up
Later   AI tiers 2–3, AoE, doors & dynamic environments, triggers, GM overrides, social & exploration
Always  Hardening backlog, pulled in by playtesting
```

H2.2 can run alongside H2.1 since they touch different code, in either order: in H2.1 no AI-controlled combatant has class abilities (monsters keep profiles, Q7), and the scoring AI uses them for free once it lands (`SPRINT_H2_1.md`, decided 2026-12-23). It must land before monsters or AI-controlled characters get class abilities. H2.3 and H2.4 can swap places if the world map is wanted first, with victory loot added to H2.4 instead.

---

## Planned Data Changes (High Level)

Details belong to each slice's design doc.

- **Character**: class id, level, XP, ability choices; persistent HP / status as the design decides. Remove `Race`, `BaseStats` and the D&D meaning of `Class` / `Level`; `CombatProfile` (preset id) replaced by the class.
- **Class catalog** (JSON): base profile values, growth per level, ability pool and choices, possibly ley affinities.
- **Item catalog** (JSON) and an **inventory** table (character or party).
- **World map files** (JSON) and **encounter definitions** (from battle presets).
- **Campaign progress**: party, current node, cleared nodes, loot taken (Postgres). Links from `Encounter` to the world node it was fought at.
- **`EncounterCombatant.Profile`** snapshot unchanged in shape; built from class + level + equipment instead of a preset.

---

## Decisions Carried Forward

Everything in the archive's decisions log still holds except:

| Decision | Was | Now |
|---|---|---|
| Character progression | Abilities over classes (`GAME_DESIGN.md`) | Classes are the core of progression (2026-12-22) |
| Character stats & progression | Deferred until after 3C; six-stat model as reference | No core stats: class + level + equipment produce the profile (Q1, 2026-12-22) |
| Ability loadouts | On the profile preset (`ABILITIES.md` A2) | From class, level, choices and items (H2.1 / H2.3); still snapshotted per combatant |
| Persistent inventory | With progression, after the stats decision | H2.3 |
| Sequencing | 3D → 4 → 5 after 3C | Phase H2 first; 3D / 4 items under Later; hardening as a backlog |

---

## Horizon 2 Decisions

All 27 were settled on 2026-12-22. Each H2.0 design doc starts from them as locked decisions and adds its own details (exact classes, numbers, formats); a change to one of these is noted here.

### Classes & progression
- **Q1. Core stats?** ✅ **Decided (2026-12-22): no core stats.** Class base values + per-level growth + equipment produce the combat profile directly, and growth tables give each class its trade-offs. The six-stat model is retired (kept for reference in `DESIGN_SPIKE.md` D4 and the archive).
- **Q2. What a class grants.** ✅ **Decided (2026-12-22):** base profile values, growth per level, an ability pool, **ley affinities**, **weapon / armour proficiencies** (which kinds of equipment it uses well; ties into Q14) and **passive traits** (always-on class features beyond profile numbers). A magic source is not reserved now; it can be added with Horizon 3.
- **Q3. Choice within a class.** ✅ **Decided (2026-12-22): pick one of two or three at set levels**; the rest of the class's progression is fixed. Subclass branches may come later.
- **Q4. Multiclassing or changing class.** ✅ **Decided (2026-12-22): not in Horizon 2, planned for later.** One class per character for now, but the character build (class + level + choices → profile) should leave room for a second class.
- **Q5. Level cap and pace.** ✅ **Decided (2026-12-22): about 10 levels**, a choice every two or three levels, roughly two to four battles per level, so one world map takes a character most of the way. Easy to extend.
- **Q6. The first classes.** ✅ **Decided (2026-12-22): five or six classes in H2.1**, including a dedicated healer / support and a hider / rogue alongside roles grown from Bruiser, Skirmisher, Scout and a caster. The exact list is drafted in `CLASSES_AND_PROGRESSION.md`; with this many classes, H2.1 may split into a framework PR and a content PR.
- **Q7. Do monsters have classes?** ✅ **Decided (2026-12-22): no**, monsters keep hand-authored profiles. Rival adventurer parties may use classes later.
- **Q8. Respec.** ✅ **Decided (2026-12-22): yes.** Level-up choices can be re-picked at towns for coin (25 × level, `ITEMS.md` IT11); the class itself stays.

### Persistence & the party
- **Q9. Who plays Horizon 2 first.** ✅ **Decided (2026-12-22): solo party first.** One user owns and commands several persistent characters against AI enemies, as in Quick Battle. GM-led group play comes after; party ownership shouldn't rule it out.
- **Q10. HP between battles.** ✅ **Decided (2026-12-22): HP carries over**; resting (and healing consumables) restores it, so the route across the world map matters. Outside battle: consumables, plus the Mystic's *Tend Wounds* after each victory; resting is limited by rations (`WORLD_MAP.md` WM8–WM9).
- **Q11. Downed or Dead when a battle ends.** ✅ **Decided (2026-12-22): injury, no permadeath.** A character Downed, Stable or Dead at the end of a battle survives with a lasting injury (e.g. reduced max HP) until the party rests. A party wipe sends the party back to its last rest point. Injuries: −10% max HP each, up to 3 (`CLASSES_AND_PROGRESSION.md` CP14); what counts as a rest goes in `WORLD_MAP.md`.
- **Q12. What resets after a battle.** ✅ **Decided (2026-12-22): cooldowns and conditions clear.** HP (Q10), injuries (Q11) and consumable charges (Q15) carry over.
- **Q13. Quick Battle in Horizon 2.** ✅ **Decided (2026-12-22): stays throwaway; preset combatants can be a class at a level** (with items) as well as a raw profile. No "with my party" mode or world-node shortcut for now.

### Items
- **Q14. Equipment slots.** ✅ **Decided (2026-12-22): weapon, armour, trinket.** The weapon sets the damage die and melee or ranged; armour changes Dodge / damage taken; a trinket can change anything in the modifier vocabulary (ley, vision, AP, …). Class proficiencies (Q2) decide which weapons and armour a class uses well; what happens off-proficiency is for `ITEMS.md`.
- **Q15. Consumables.** ✅ **Decided (2026-12-22): charges persist.** Consumables are abilities with charges that cost AP; spent charges stay spent across battles until restocked from loot or shops (rechargeable item powers refill when the party rests).
- **Q16. Where loot comes from.** ✅ **Decided (2026-12-22): all four**: victory rewards (listed on the encounter definition), chest / treasure nodes on the world map, enemy drops (specific enemies carry items that drop when they fall), and **pickups on battle cells** (picked up with an action mid-fight). Cell pickups and drops need items on the battle map and a pick-up action, so they're their own slice, H2.3b.
- **Q17. Inventory limits and ownership.** ✅ **Decided (2026-12-22): party stash + equipped.** Unequipped items sit in a shared party stash with no limit; each character has its three equipment slots plus a few quick-use consumable slots, which are what it can use in battle.
- **Q18. Currency and shops.** ✅ **Decided by Q20 (2026-12-22): in Horizon 2.** Shop nodes need a currency, earned from victories, chests and events and spent on items. Prices and selling go in `ITEMS.md`.

### World map
- **Q19. Shape.** ✅ **Decided (2026-12-22): a node graph.** Locations joined by paths; each battle node points at a map file plus an encounter definition.
- **Q20. Node types and revisiting.** ✅ **Decided (2026-12-22):** battle, rest (a safe camp; plus towns, `WORLD_MAP.md` WM2), chest, **event** (short text choices with outcomes such as loot, a fight or a condition) and **shop** (needs currency, Q18). Cleared battle nodes stay cleared; enemies don't return. Shops and events can be their own slice after H2.4 if the first world map is kept small.
- **Q21. Hidden information on the world map.** ✅ **Decided (2026-12-22): hidden until adjacent.** Nodes beyond the next step show as unknown until reached or scouted. Whether scouting is a class trait or an item is for `WORLD_MAP.md`.
- **Q22. Encounter definitions and scaling.** ✅ **Decided (2026-12-22): fixed and hand-tuned.** Encounter definitions are built from battle presets with a set difficulty; areas get harder further along the map. No scaling to party level.

### Enemy AI
- **Q23. Architecture.** ✅ **Decided (2026-12-22): a scoring AI in H2.2**, with today's behaviour pinned by the existing tests.
- **Q24. Behaviour data.** ✅ **Decided (2026-12-22):** a monster profile names its behaviour (a weight profile such as `instinctive` or `tactical`); an encounter definition can override it per monster.
- **Q25. Look-ahead.** ✅ **Decided (2026-12-22): estimate** (hit chance × damage, reach, sight, threat). Simulating with `RoundResolver` stays an option for strategic-tier bosses if estimates prove too weak.

### Hardening
- **Q26. Losing a battle in progress.** ✅ **Decided (2026-12-22): acceptable for now.** A Redis restart mid-battle may lose that battle, never progress already saved; AOF makes it rare. No Postgres checkpoints per round.
- **Q27. Rejoin scope.** ✅ **Decided (2026-12-22): rejoin at planning.** Rejoining mid-playback shows the round's end state; no replay.
