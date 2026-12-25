# Enemy AI — Design (H2.0)

> **Status:** ✅ Locked 2026-12-22. Decisions with a Q-number were settled in `ROADMAP_STRATEGIC.md` (Horizon 2 Decisions: Q23 scoring AI, Q24 behaviour on the profile with encounter override, Q25 estimate rather than simulate); the rest were proposed in the draft and confirmed the same day, with two additions: fleeing combatants can **escape off the map edge** with an Escape action that anyone, party included, can use (EA7, EA14), and an **AI-vs-AI balance harness** is built in H2.2 (EA13). The decisions are locked; weights, caps and thresholds are starting points, tuned without reopening the doc. Change a decision here, with a note, if implementation shows it doesn't work.
>
> **Builds on:** `GAME_DESIGN.md` (Adaptive Encounters: the three tiers; How Enemies Decide), `ABILITIES.md` A13 (the AI's first ability rules), `SPRINT_3B4.md` C14, `SPRINT_3B6.md` X15, `SPRINT_3M.md` M23, `SPRINT_3C.md` V13 / H8 (the rules the current AI grew), `CLASSES_AND_PROGRESSION.md` CP17, `ITEMS.md` IT15.
>
> **Feeds:** the H2.2 sprint doc (restructure), and later the AI tier slices (archive 3D.1–3D.3).

---

## Goal

The roadmap's worry is that every new feature means another round of AI work. This doc does two things about it:

1. **An architecture** where a new ability, item, trait or condition built from existing pieces needs **no AI change**, and a new kind of mechanic needs **one** small, local addition.
2. **A map of the future:** for each planned feature, what it will cost the AI (the impact table below), so there are no surprises.

It doesn't try to make the AI smart yet. H2.2 restructures it with today's behaviour. The smarter tiers come after classes and items exist, because they decide what smart play is.

---

## What exists today

`EnemyAi.PlanRound` (`RpgGame.Rules`, about 800 lines) is an **ordered rule chain** run for each AI combatant in turn:

hide if unseen → heal an ally in trouble → a buff or debuff → pick the nearest enemy → attack it if in reach → a shooter shoots if it sees it, else walks to a cell that sees it → Charge if one reaches → walk toward it (Disengage if the walk provokes) and attack with what's left → end the queue with a ready prepared reaction if its trigger could happen, else Defend.

Each step was added by a slice (3B.3 abilities, 3B.4 conditions, 3B.6 reactions, 3M sight and shooters, 3C hiding), and each knows about specific mechanics ("a ranged attack ability", "Charge", "Intercept"). It's pure and deterministic. AI combatants plan in order and reserve the paths earlier ones chose. It knows every position except Hidden enemies (it doesn't respect fog: `SPRINT_3C.md` V13). It assumes players stand still. Its behaviour is pinned by 32 `EnemyAiTests` and 36 AI scenarios.

**Why it won't scale:** classes add about 35 abilities (`CLASSES_AND_PROGRESSION.md`), items add more, and a rule chain makes each one a question of "which step does this belong to, and what does it beat?". The chain also can't compare options: it takes the first rule that fits, so "heal the Bruiser or finish off the Scout?" is decided by rule order, not by which is better.

---

## Decisions

### EA1. Generate, score, pick ✅ (Q23)

For each AI combatant, in order:

```
Knowledge  ──►  Generate candidate queues  ──►  Score each (weighted considerations)  ──►  Pick the best  ──►  Reserve cells / paths, record team intent
(what its team knows)    (from its abilities' data)       (its behaviour's weights)            (ties: generation order)
```

The output is the same as today: an AP queue per combatant, valid by `PlanValidator`. The Api side (`AiPlanningService`, GM overrides, auto lock-in) doesn't change. Everything stays in `RpgGame.Rules`, pure and deterministic, with no dice.

Code shape (in `Rules/Ai/`): `AiKnowledge`, `CandidateGenerator`, one class per consideration, `Behaviour`, `Scorer`, `TeamIntent`, and `EnemyAi.PlanRound` as the entry point.

### EA2. Candidates are built from ability data ✅

A candidate is a whole AP queue in **four parts**, which keeps the number of candidates manageable:

1. **Opener** (optional): a heal, buff or debuff from where it stands.
2. **Positioning**: stay, move or Disengage to a **candidate cell**, or a movement ability (Charge, Dash, Rampage, Vanish).
3. **Main**: attacks on one target (basic attacks and attack abilities, repeated while AP lasts), or an ability on chosen targets.
4. **Finish** (optional): a prepared reaction, Hide, Defend, or Call Out.

Candidate cells aren't every reachable cell. They're the current cell, plus for each known enemy the 2–3 cheapest cells in reach of it (melee) or seeing it within range (ranged), plus the best few reachable cells for high ground, ley power and cover, plus retreat cells when fleeing (EA7). Abilities are read from their **data**: targeting kind (combatant, combatants, auto, self, trigger), filter, range, effects. So any new ability made of existing targeting and effect kinds generates candidates with no new code. Costs, cooldowns, charges and the movement budget are checked with the same helpers `PlanValidator` uses, so an illegal candidate is never produced.

**Cap:** at most about 300 candidates per combatant. Cells and targets are trimmed (nearest and most valuable first) before combining.

### EA3. Scores are estimates in HP-equivalents ✅ (Q25)

Each consideration turns a candidate into a number in **expected HP**: HP dealt, healed, saved or put at risk. That keeps weights near 1 and readable ("risk counts 0.6 of damage"). No simulation: estimates use the same maths as the resolver (`AttackRoll`, `ConditionMath`, `Elevation`, `Channeling`).

| Consideration | Estimates |
|---|---|
| **Damage** | Σ over attacks: P(hit) × expected damage. P(hit) from accuracy + high ground + ambush + conditions + Channeling against Dodge (+ the target's conditions); damage after damage-taken modifiers. Diminishing: damage past the target's remaining HP (counting damage teammates already planned, EA6) is worth little |
| **Drop** | P(the target drops) × the target's **value**: its expected damage per round (threat) plus a bonus for healers |
| **Healing** | Expected HP restored, capped at missing HP; reviving a Downed ally counts its whole value |
| **Conditions** | Worked out from the condition's modifiers, not per condition: accuracy / dodge changes × the attacks they'll affect × 5% per point; damage dealt / taken changes × expected hits; periodic damage × duration; Stunned ≈ the target's value for a round; Rooted / Slowed ≈ the value of the target's movement; × P(it lands) (hit, resist). So new conditions are valued with no new code |
| **Risk** | Expected damage the combatant takes next round where it ends up: from each known enemy that could reach or shoot that cell (movement + reach / range, sight), plus opportunity attacks its path provokes (exact) |
| **Position** | Height (the +2 to hit it would get or give), ley power × its affinities' value, cover (out of enemy sight), distance preference (shooters keep their distance, casters stay behind allies) |
| **Resources** | Cooldowns used (small), charges used (scarce: worth more the fewer left, `ITEMS.md` IT15), AP left unused (a small penalty) |
| **Objective** | (later) holding a cell, guarding an ally, reaching an exit |

**A new effect kind needs one estimator** (e.g. `remove_condition` = the value of the conditions removed). **A new mechanic needs one consideration** (e.g. hazard cells add to Risk).

### EA4. Behaviours are weight profiles ✅ (Q24)

A behaviour is a JSON entry in `server/src/RpgGame.Api/Ai/behaviours.json`, validated at startup and snapshotted onto the combatant like abilities:

```jsonc
{ "id": "tactical", "name": "Tactical",
  "weights": { "damage": 1.0, "drop": 1.5, "healing": 1.0, "conditions": 1.0, "risk": 0.6, "position": 0.5, "resources": 1.0 },
  "targeting": "best",             // "nearest" = only the nearest known enemy is a candidate target
  "flee": { "belowHpPercent": 0 },  // 0 = never
  "usesReactions": true }
```

A monster profile names its behaviour (`"behaviour": "instinctive"`); an encounter definition or battle preset can override it per monster (Q24). No behaviour = `standard`.

| Behaviour | Tier | What it does |
|---|---|---|
| `standard` | — | Today's behaviour, reproduced by weights (EA8). The default until tiers are tuned |
| `instinctive` | 1 | Nearest target only, little care for risk or position, flees below 25% HP. Beasts, undead |
| `tactical` | 2 | Best target (focus fire on the wounded and the dangerous), weighs risk, seeks high ground, ley points and cover, regroups when the team has lost half its number. Soldiers, clever monsters |
| `strategic` | 3 | (later) Tactical, plus team roles and memory of the party's habits (EA10). Bosses, rival parties |

### EA5. Knowledge: what the AI knows ✅

All candidates are generated and scored on `AiKnowledge`: the encounter state as its **team** knows it. In H2.2 that's today's rule: everything except Hidden enemies (`SPRINT_3C.md` H8). H2.2 PR 4 (EA12) makes it respect fog: the team sees what its members see, plus its own last known positions (`IntelTracker` with a team key, like the party's). Because every consideration reads `AiKnowledge`, that switch changes no consideration.

### EA6. Team coordination by shared intent ✅

Combatants still plan one at a time in combatant order (deterministic; the Api passes them in `SortOrder`). After each one picks, `TeamIntent` records:
- cells and paths it reserved (as today);
- expected damage it plans on each target, so the next one sees "the Scout is probably dead already" through Damage's diminishing returns. **Focus fire, and spreading out once a kill is likely, emerge from this** with no extra rule;
- healing planned on each ally, so two healers don't both heal the same one.

### EA7. Fleeing ✅

A behaviour with `flee.belowHpPercent` above 0 switches a combatant into **flee** when its HP is below it: candidates gain retreat cells (furthest from known enemies by path, preferring out-of-sight cells) and **the nearest map-edge cells it can reach**, Risk's weight goes up, and Damage's goes down. Standing on an edge cell, a fleeing combatant uses **Escape** (EA14) and leaves the fight. Cornered (no cell safer than where it is and no edge in reach) it fights as usual.

### EA8. Moving over: side by side, then switch ✅

1. Build the new AI **next to** the old one. `standard` weights are tuned until the new AI makes the same plan as the old one across the 36 AI scenarios and 32 `EnemyAiTests`, with a comparison test that lists every difference.
2. Each remaining difference is reviewed: either the old choice was **incidental** (a tie broken one way, a rule order that didn't matter) and the test is rewritten to pin the intent ("heals the Downed ally"), noted in the sprint doc; or it was **meant**, and the weights or generator are fixed.
3. Switch the default, then delete the old chain.

### EA9. The AI explains itself ✅

Each plan carries its top few considerations: "Goblin Archer → Twin Shot on Kestrel, Mira: damage 6.1, drop 0.4 × 9; risk −2.0". `AiPlanningService` logs it; **dev builds only** show it in the GM view and the Scene Lab (a tooltip on an AI combatant's queue). It's never sent in live play. This is what makes tuning weights possible without guessing.

### EA10. Tier 3 (later): roles and memory ✅ (outline)

Not built in H2. Noted so the architecture leaves room:
- **Roles:** before individual planning, a team step assigns roles (holder of a ley point, flanker, bait, guard) that add an Objective consideration per combatant.
- **Memory:** a per-encounter record of the party's habits (which target the party focuses, which ability opens their rounds), kept in Redis (`encounter:{id}:ai_memory`), read as considerations ("protect the one they always focus").
- **Look-ahead:** for bosses only, if estimates prove too weak, simulate the top few candidates with `RoundResolver` against a guess of the party's moves (Q25 leaves this open).

### EA11. Performance and determinism ✅

Planning every AI combatant must take under **50 ms** for 10 combatants on a 60×60 map (distance fields and threat maps computed once per round, candidate caps). A test pins this roughly. Same input, same plans: no dice, no hash-order iteration, and ties broken by generation order.

### EA12. Slicing (H2.2) ✅

- **PR 1, framework next to the old AI:** knowledge, generator, considerations, scorer, team intent, `standard` behaviour, the comparison test. The old AI stays the default.
- **PR 2, switch:** reviewed differences, rewritten tests, new AI as default, old chain deleted.
- *(2026-12-23, `SPRINT_H2_2.md`: the Escape action is split out of PR 3 as its own PR 3a, before behaviours (3b); it can be built alongside PRs 1–2.)* *(2026-12-25: PR 3a is built: anyone can Escape, but the AI doesn't until 3b.)*
- **PR 3, behaviours:** `behaviours.json`, `behaviour` on profiles and presets, `instinctive` with fleeing, the **Escape** action (EA14), monster profiles given behaviours by type (beasts `instinctive`; soldiers `tactical` once it's tuned; `standard` only as the fallback), reasons in logs and the dev UI.
- **PR 4, fog:** `AiKnowledge` from the team's sight and memory (EA5).
- **PR 5, balance harness** (EA13). Can come any time after PR 2.
- **Later (tier slices):** `tactical` tuned against real classes and items, then `strategic` (EA10).

### EA13. AI-vs-AI balance harness ✅

A command-line tool in the tests project that plays a battle preset many times with the AI on **both** sides (seeded dice, a different seed each run) and reports win rates, average rounds, damage per combatant and how often each ability was used. It's how the six classes and the items get tuned: "a level-3 Ranger + Vanguard + Mystic beat the Ruins goblins 62% of the time; Firebolt II is used twice as often as anything else". It uses the real `RoundResolver` and AI, so it runs in seconds with no server.

### EA14. Escape off the map edge ✅

A new action, **Escape** (`"escape"`, 1 AP), usable by **any** combatant standing on a map-edge cell when its tick is reached. It resolves in the Effects phase, so attacks in the same tick can still drop the escaper first. An escaped combatant **leaves the battle**: off the map, untargetable, out of the fight for the win check (`EncounterEndCheck` counts escaped like Downed: a side with nobody standing on the map has lost), reported in the feed ("Goblin escapes") and played as its own beat. A Stunned combatant can't escape (its action is blocked like any other).
- **Enemies** escape only when fleeing (EA7). An escaped enemy drops nothing (`ITEMS.md` IT8). The encounter's victory reward and XP are unchanged (fixed per encounter, Q22).
- **Party characters** can escape too. A character who escapes leaves safely, with no injury. If every party character still standing escapes, the battle ends as a **retreat**: a loss without a wipe. On the world map (`WORLD_MAP.md` WM7) a retreat sends the party back one node; the encounter resets, the haul is kept, no coin is lost, and Downed or Stable characters left behind are dragged out with 2 injuries.
- **Engine:** `ActionType.Escape`, a new combatant status `Escaped` (not defeated, not on the map), validation (an edge cell where the move queue before it ends), Redis (escaped combatants join the out-of-fight set with an `escaped` status) and the client (the action bar offers it on an edge cell).

---

## How planned features reach the AI

| Feature | Slice | AI work |
|---|---|---|
| Class abilities (existing effect kinds) | H2.1 | **None**: generated and scored from data |
| Ability upgrades | H2.1 | **None** (separate abilities) |
| Traits: profile and always-on modifiers | H2.1 | **None** (profile values; `ConditionMath`) |
| Traits: rule hooks (Bloodlust, Ambusher, Field Medic, Ley-Touched, …) | H2.1+ | **Optional**: a term in the matching estimator (e.g. Ambusher in Damage's ambush bonus). Without it the AI just undervalues the trait |
| Weapons: melee / ranged dice, ranged range | H2.3 | **Small**: the generator reads the basic ranged attack's range; Damage reads the right die |
| Consumables, item powers | H2.3 | **None** beyond charges in Resources (IT15) |
| Items on the battlefield | H2.3b | **Later**: a Pick Up candidate + the item's value. Enemies don't pick up in H2.3b |
| New effect kinds: `remove_condition`, taunt, forced movement | Later | **One estimator each**; taunt also limits the taunted combatant's targets in the generator |
| AoE shapes on cells | Later (4.1) | **Generator**: candidate cells for the shape (cells near clusters of enemies); Damage already sums over targets |
| Doors, levers, interactive objects | Later (3D.4) | **Generator** (open / close candidates) + **Position** / **Risk** (a closed door blocks paths and sight; needs paths with door states) |
| Hazards, fire spread, changing terrain | Later (3D.4) | **Risk**: a hazard cell's expected damage |
| Ley points that drift, surge, deplete; ley lines | Later (3D.4) | **None** for the current state (Position reads the ley field); predicting changes is Tier 3 |
| Aspects (opposed ley points harm) | Later (3D.4) | **Position**: a harmful cell scores negative through its condition's value |
| Reinforcements, triggers, objectives | Later (4.4) | **Objective** consideration with parameters from the encounter definition; triggers may change behaviours |
| Fog respected by the AI | H2.2 PR 4 | **Knowledge only** (EA5) |
| Rival parties built from classes | Later | **None**: any ability works; give them a behaviour |
| World map, encounter definitions | H2.4 | **None** tactically; definitions pick behaviours (Q24); no scaling (Q22) |
| GM overrides | — | Unchanged: a GM plan wins over the AI's |

---

## Testing

- **Kept:** the AI scenarios (`Scenarios/*.json` with `"ai"`) and `EnemyAiTests`, rewritten to pin intent where EA8 finds incidental choices.
- **New:** unit tests per consideration (e.g. Damage's P(hit) against `AttackRoll` for the same inputs), generator tests (every candidate passes `PlanValidator`), a performance test (EA11), and behaviour tests (an `instinctive` Wolf at 20% HP retreats; a `tactical` Archer shoots the wounded healer over the full-HP Vanguard).
- **Scenario format:** `expect.aiReason` can pin the chosen plan's top consideration, so a scenario can say *why*, not just *what*.

---

## Changes to other docs when this locks

- `GAME_DESIGN.md` "How Enemies Decide": "planned direction" becomes the locked design.
- `ROADMAP_STRATEGIC.md`: H2.2 PR plan; mark this doc locked; Later's AI tiers point at EA4 / EA10.
- `CLAUDE.md`: the AI's description once built.

---

## Resolved questions (2026-12-22)

1. **Moving over:** side by side; tests that pinned incidental choices are rewritten to pin the intent (EA8).
2. **Fog for the AI:** enemies respect fog, in H2.2 PR 4 (EA5).
3. **Fleeing:** fleeing combatants escape off the map edge with an Escape action that anyone can use; a party that all escapes has retreated (EA7, EA14; retreat costs in `WORLD_MAP.md`).
4. **Default behaviour:** monsters get behaviours by type in PR 3; `standard` is only the fallback (EA12).
5. **Predicting players:** the AI keeps assuming players stand still; Risk counts where they could reach. Prediction can come with Tier 3 (EA10).
6. **Showing reasons:** dev builds only (EA9).
7. **Balance harness:** built in H2.2 (EA13).
8. **Performance budget:** 50 ms for 10 combatants on 60×60 kept as the target (EA11).
