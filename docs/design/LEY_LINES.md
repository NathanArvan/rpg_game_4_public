# Ley Lines — Design Spike (Slice 3M.5)

> **Status:** 📝 **Draft (started 2026-11-27)** — not locked. Each section gives options and a recommendation; §13 collects the decisions to lock before 3M.5 (PR 4 of `SPRINT_3M.md`) is rewritten from this doc.
>
> **Already decided (2026-11-27):**
> - **One concept, not two.** Ley points and resonance merge into a single idea: parts of the map where ley energy surfaces and affects characters and abilities. Terminology for now: **ley lines** and **ley points**.
> - **Characters use ley energy in different ways.** Depending on the character, ley energy improves damage, hit chance, ability cooldowns or other aspects of the character. This changes the roadmap somewhat (§11).
>
> **Replaces, once locked:** the Ley Points and Resonance sections of `MAGIC_SYSTEM.md` (that doc keeps its history and the deferred internal-sources section), `SPRINT_3M.md` M15–M19, and the `resonanceBonus` / `leyBonus` placeholders. See §12 for what changes where.
>
> **Depends on:** 3M.2 (map files, line of sight), 3B.4 (conditions: the modifier model this design reuses). No stat dependency.

---

## 1. Where we are

Built so far (3B.3 / 3B.4), and nothing more:

- Abilities have `tags`, which can include the old resonance types (`flame`, `holy`, …).
- `AbilityCatalog` validates an optional `resonanceScaling` block, but it isn't stored on the ability snapshot or applied. Firebolt has one (`flame`: +2 damage per level, `ember` at 2, `burning` at 3).
- `RoundResolver` has two damage and heal slots, `resonanceBonus` and `leyBonus`, that are always 0.
- There's no map data, no Channeling and nothing on screen.

The old plan (`MAGIC_SYSTEM.md`) had two systems that overlapped. **Ley points** were cells with a `power` that boosted magical abilities and cut cooldowns. **Resonance** was a map-wide level per energy type (12 or so types, 0–3) that boosted abilities with matching tags. An attuned ley point raised a resonance locally, and resonance zones (3D.4) overrode it per cell. All three come down to "an area of cells with an energy type and a strength". This doc makes that the only concept.

So the starting point is clean: nothing built has to be kept, apart from ability tags.

## 2. What a good model has to do here

| Criterion | Why it matters in this game |
|---|---|
| **One concept** | One thing to author, draw, explain and test. No interaction rules between two systems |
| **Readable at planning time** | Everyone plans at once. A player must see where ley energy is, how strong, and what it would do for *this* character, before committing |
| **Creates positional decisions** | Ley points are objectives worth AP and movement to take and to deny, like high ground (`GAME_DESIGN.md`) |
| **Different characters, different payoffs** | A brawler, a marksman and a caster should all want ley points, for different reasons, so fighting over them involves the whole party and not just casters |
| **Reuses what exists** | Conditions already model "modifiers on a combatant" (accuracy, dodge, damage dealt and taken, movement, AP). Ley energy should feed that model, not add a parallel one |
| **Fits the tick model** | Applies at a clear moment (after the tick's Movement, like the old Channeling), no new phase |
| **Can change later** | 3D.4 wants volatile ley points and shifting energy. The data shape has to allow areas to move, grow, change strength or type mid-fight, even if nothing changes in 3M.5 |
| **Cheap to author** | Maps are hand-written files |

---

## 3. The concept

**Recommendation: a map has a list of ley points. A ley point is an area of cells where ley energy surfaces, with a `power` and an optional `aspect`. A ley line is a ley point whose area is a line of cells.**

- **Ley lines** are the flavour: the network of energy under the world. Mechanically, a ley line is just a ley point shaped as a path, so it can run along a river, a road or a wall of a temple.
- **Power** 1–3: how much energy surfaces there.
- **Aspect** (optional): what kind of energy (the old resonance types: flame, stone, holy, death, …). A ley point with no aspect is **raw** energy.
- A combatant standing on any cell of a ley point is **Channeling** it (§6).

Options considered:

| Option | For | Against |
|---|---|---|
| **A. One object, ley point, with a shape** (recommended) | One thing; lines, nodes and big areas are all the same rules; each has an id, so 3D.4 can move or change one | Shapes need a small vocabulary (§4) |
| B. Ley points and ley lines as two objects with different rules (e.g. lines carry energy between points) | Richer fiction ("cut the line to starve the node") | Two systems again; the interaction rules are exactly what we're removing. Could come back in 3D.4 as a change *between* ley points |
| C. A per-cell ley layer (rows of digits, like `heights`) | Authoring matches terrain and heights; dynamic changes are cell edits | Aspect needs a second layer of letters; individual ley points have no identity, so "this node surges" is hard to say |

With A, the rules engine still reads a **per-cell lookup** (`power`, `aspect` at a cell), compiled from the list when the encounter starts. That gives C's simplicity where it matters (rules, pathfinding, display) and keeps A's identity for authoring and for 3D.4.

### 3.1 Overlaps

Two ley points can cover the same cell (a ley line running through a node). **Recommendation: the cell takes the stronger one** (higher power; ties go to the one listed first in the map file). No stacking. Simple, and the map shows a single value per cell.

### 3.2 Map-wide energy

The old resonance profile made a whole map "flame 2". **Recommendation: drop map-wide energy as a separate thing.** A map that should feel fiery gets several flame ley points, or one big area. If a map really wants it everywhere, the `all` shape (§4) covers it, but it's discouraged: energy everywhere isn't a positional decision.

## 4. Map format

```jsonc
"ley": [
  { "id": "heart",  "shape": "point", "at": [12, 9],  "power": 3 },                         // raw node, one cell
  { "id": "forge",  "shape": "area",  "at": [4, 15],  "radius": 1, "power": 2, "aspect": "flame" },
  { "id": "river",  "shape": "line",  "path": [[0, 6], [9, 6], [14, 11]], "power": 1, "aspect": "water" }
]
```

| Shape | Cells | Notes |
|---|---|---|
| `point` | the one cell `at` | |
| `area` | every cell within Chebyshev `radius` (1–3) of `at` | the old ley point with a radius |
| `line` | the cells along the `path` waypoints, joined with straight Chebyshev segments | a ley line; floor cells only (walls on the way are skipped) |
| `all` | every floor cell | discouraged (§3.2) |

- Ids are unique within the map and appear in tooltips, the feed and 3D.4 events.
- Validation in `MapCatalog`: power 1–3, a known aspect, cells on the map, at least one floor cell per ley point.
- Copied into `encounter:map:{encounterId}` as `ley` (list) when the encounter starts, and sent on `MapDto`. The compiled per-cell lookup is rebuilt from it wherever it's needed (Rules, client), so 3D.4 only ever changes the list.
- A text-layer alternative (C) can be added later as an authoring shortcut that compiles to the same list.

## 5. What ley energy does: affinities

This is the heart of "different characters use it differently".

**Recommendation: each combat profile has a ley affinity. An affinity is a small, named bundle of modifiers that scale with the power of the ley point the combatant is Channeling. Channeling works like a condition that the resolver puts on and takes off as people move.**

```jsonc
// server/src/RpgGame.Api/Ley/affinities.json  (a catalog, like conditions.json)
{
  "id": "ravager", "name": "Ravager",
  "description": "Ley energy floods your strikes: +1 melee damage per power.",
  "perPower": { "damageDealt": 1, "attackKind": "melee" }
}
```

- `perPower` uses the **condition modifier vocabulary** (`SPRINT_3B4.md` C3: `accuracy`, `dodge`, `attackKind`, `damageDealt`, `damageTaken`, `movement`, `ap`, `periodic`), multiplied by the ley point's power. Two new fields, which only affinities use at first: `cooldownReduction` (rounds off an ability used while Channeling, min cooldown 1) and `healingDone` (flat + to heals).
- Channeling then becomes an **active condition** with the computed modifiers, named after the affinity ("Channeling: Ravager +2"). Everything that already reads conditions (`ConditionMath`, the hit check, damage dealt and taken, the tracker's condition chips, the round timeline's roll details) shows and applies it with no new code paths. It's never stored in the conditions hash: it's derived from position (§6).
- A profile has at most one affinity (`leyAffinity` in `profiles.json`, a battle-preset override like the others). **No affinity = ley energy does nothing for you.** Grunts might have none, which makes ley points a party advantage unless the GM gives enemies one.

### 5.1 Starting affinities

| Affinity | Per power | Plays like | Shipped profile (proposal) |
|---|---|---|---|
| **Ravager** | +1 melee damage | Brawler who wants to fight *on* the node | Bruiser, Brute |
| **Marksman** | +1 ranged accuracy | Shooter who wants a ley point with sight lines | Scout |
| **Adept** | −1 cooldown on abilities used while Channeling (max −2), min 1 | Caster who cycles abilities faster | Goblin Shaman (preset), a future caster profile |
| **Mender** | +1 healing done | Healer who holds a node behind the line | Skirmisher (has Mend) |
| **Warden** | +1 Dodge | Tank who is hard to dislodge from a node | (preset only, for testing) |
| **Strider** | +1 movement (budget) | Skirmisher who uses lines as highways | (preset only, for testing) |

Numbers are placeholders. Six is enough to show the range (offence, accuracy, cooldowns, healing, defence, mobility) without designing a class system.

Options considered:

| Option | For | Against |
|---|---|---|
| **A. Affinity per profile, modifiers scaled by power** (recommended) | One field per profile; reuses conditions; each character visibly benefits differently; works for monsters too | Identity lives on the profile, which is hand-authored until progression |
| B. Bonus by ability tag (the old resonance: abilities tagged `flame` get +damage) | Ties into existing tags | Only casters with tagged abilities benefit; martial characters ignore ley points |
| C. Everyone gets the same bonus (old raw ley point: +power damage on magic) | Simplest | Exactly what the "different characters" decision rules out |
| D. Several affinities per character | More build variety | Stacking and display complexity; wait for progression |

## 6. Channeling: when it applies

**Recommendation: same timing as conditions (`SPRINT_3B4.md` C6), worked out from where you stand.**

| What the affinity changes | Based on where you stand | Why |
|---|---|---|
| Hit chance, Dodge, damage dealt and taken, healing done | **when the action or attack resolves**: after the tick's Movement for Attack-phase actions; at the step for reactions | Stepping off the node in tick 1 means no bonus in tick 1 (`MAGIC_SYSTEM.md`'s counterplay, kept) |
| Cooldown reduction | when the ability's tick is reached (where the cooldown starts) | Same moment the cooldown is set today |
| Budgets (movement, AP) | **at the start of the round** (planning) | Budgets never change mid-plan (C6); "start the round on the node" is readable |
| Periodic effects (if an affinity ever has one) | at end of round, where you stand then | Like periodic conditions |

- Recomputed by the resolver after every tick's Movement phase (and at each movement step for reactions), the old `recompute_channeling()`.
- **Any number of combatants** can Channel the same ley point. Ley points aren't owned; holding one means keeping enemies off it.
- Downed, Stable or Dead combatants don't Channel.
- **Planning preview:** the client works it out for where the queued moves end, and shows it on the action bar and ability tooltips ("Channeling Heart: +3 melee damage").

## 7. Aspects

Aspect is what makes one map's ley energy feel different from another's: a flame forge, a holy shrine, a death-soaked crypt.

**Recommendation: an aspected ley point works as raw energy for everyone, and counts as one power higher (max 4) for actions that share its aspect.** "Shares its aspect" = an ability with that tag. Basic attacks have no aspect.

- Every ley point is useful to every affinity, so aspect never makes a node worthless to half the party (which the old attuned-only rule did).
- Aspect still matters to builds: a fire caster on a flame forge gets more out of it than anyone else.
- It keeps ability tags meaningful without a per-ability scaling table.

Options considered:

| Option | For | Against |
|---|---|---|
| **A. +1 power for matching abilities** (recommended) | Everyone benefits; matching is a bonus; one rule | Aspect is a small effect |
| B. Aspected points only help matching abilities (old attuned rule) | Strong identity | Martial affinities can't use them at all; contradicts §5's goal |
| C. Aspect matches a character attunement (profile `aspects`) instead of ability tags | Fits "class" fiction (a fire-sworn warrior) | A second profile field; ability tags already say this |
| D. Aspect is flavour only (colour, name) | Simplest | Loses the reason for aspects to exist |

### 7.1 The aspect list

Keep the 13 names `AbilityCatalog` already accepts (flame, stone, water, metal, wood, wind, holy, unholy, death, life, shadow, order, chaos) as the allowed values, so existing tags stay valid. Content in 3M.5 only needs two or three of them. The list is data-extensible.

### 7.2 Aspect effects at high power (the old threshold effects)

Firebolt's `resonanceScaling` (ember at 2, Burning at 3) was the old way to make strong energy *do* something, not just add numbers.

**Recommendation: replace `resonanceScaling` with an optional `channeled` block on an ability: extra effects it gains when its user is Channeling a ley point of at least some power that shares one of its aspects.**

```jsonc
"channeled": { "minPower": 3, "aspect": "flame",
               "effects": [ { "kind": "apply_condition", "condition": "burning", "duration": 2 } ] }
```

- It reuses ordinary ability effects (here `apply_condition`, resolved as the ability's own are). No new resolver structure.
- `aspect` optional: without it, any ley point of that power counts.
- `minPower: 1` with no aspect is how an ability **requires Channeling** (the old "power plays"): give it a `requiresChanneling` flag (see §13) and put its main effects in the block.
- `ember` (a cell effect) waits for cell effects (3D.4 / 4.1).

## 8. Display

- **Background canvas** (`SPRINT_3M.md` M2): each ley cell gets a soft glow, colour by aspect (white for raw), intensity by power. Lines draw as a continuous flowing band rather than separate cells. A small id label on hover.
- **Cell tooltip:** "Heart — raw ley energy, power 3".
- **Planning:** the action bar shows what the selected character would get where its queued moves end ("⚡ Channeling Heart (Ravager): +3 melee damage"); ability tooltips include `channeled` effects when they'd apply. Hovering a ley cell while planning shows that character's bonus there.
- **Tracker and tokens:** Channeling shows as a condition chip (a distinct ⚡ style), live during playback as people step on and off.
- **Feed and timeline:** the bonus appears like any condition modifier ("+3 Channeling" in the roll details). Feed lines don't name Channeling every tick.
- **Fog (3C.1):** ley points are always visible, as before.

## 9. Enemy AI (3M.5 minimum)

- A combatant with an affinity prefers, among equally good destination cells, one that Channels the strongest ley point it can reach (the same kind of tie-break as high ground).
- Uses `channeled` abilities when the condition is met.
- Holding and denying ley points on purpose is Tier 2 / 3 (3D.2–3D.3), as before.

## 10. Change during the fight (3D.4, shape only)

Nothing changes mid-fight in 3M.5, but the data must allow it:

- Ley points have ids and live in the per-encounter Redis map entry, so a later rule can **move** a ley point (old drift), change its **power** for a while (surge), switch it **off** for N rounds (depletion, eruption), change its **aspect**, or **add** a new one (fire spreading leaves flame energy, a mass death leaves death energy, a cleric consecrates ground).
- All the old volatility behaviours and the "changing resonance" triggers become "a change to a ley point", one mechanism. Whether changes are scheduled (announced a round ahead), triggered (by use, deaths, fire), or both, is for 3D.4.
- The client already recompiles the per-cell lookup from the list (§4), so a change is one more broadcast of the list.

## 11. Roadmap impact

- **"Classes."** The Design Decisions Log says *abilities over classes*, and character stats and progression are deferred until after 3C. This design doesn't need a class system: the affinity is a **combat profile value**, hand-authored like `conditionResist` or `opportunityAttacks`. When progression is designed, an affinity becomes something a character picks or earns, and that's where a "class" can come in if it's wanted. Recommendation: log the affinity as a profile value now, and revisit "abilities over classes" with progression rather than here.
- `MAGIC_SYSTEM.md`'s deferred **internal magic sources** (pact, body, cognitive, harmonic) are the same question: how characters connect to ley energy differently. Affinities are the minimal answer; those ideas become candidates for richer affinities later.
- **3M.5** is retitled *Ley Lines* in the roadmap. Its PR (PR 4 in `SPRINT_3M.md`) is rewritten from this doc.
- **3D.4** keeps volatility and changing energy, re-expressed as changes to ley points (§10).

## 12. What it touches (sketch, for sizing)

**Rules:** `BattleMap.Ley` (list) and a per-cell lookup; `AffinityDefinition` (`perPower` modifiers); `CombatProfile.Affinity`; Channeling computed after Movement and at reaction steps, turned into an `ActiveCondition` read through `ConditionMath`; new modifiers `cooldownReduction`, `healingDone`; the aspect +1; `AbilityDefinition.Channeled`; remove the `resonanceBonus` / `leyBonus` slots (Channeling arrives through the condition modifiers instead); `EnemyAi` tie-break.

**Api:** `Ley/affinities.json` + `AffinityCatalog`; `profiles.json` `leyAffinity` and the preset override; snapshot on the profile JSONB (migration, model snapshot only); `MapCatalog` `ley`; Redis map entry and `MapDto.Ley`; `AbilityCatalog`: `channeled` replaces `resonanceScaling` (Firebolt's data rewritten; its tests updated).

**Client:** canvas glow and lines; tooltips; Channeling preview on the action bar and ability tooltips; condition chip style.

**Docs:** `MAGIC_SYSTEM.md` (point its Ley Points / Resonance sections here), `GAME_DESIGN.md` §"environmental magic", `ABILITIES.md` (damage pipeline slots, A12), `ROADMAP_STRATEGIC.md` (3M.5, Redis contract, Combat Profile Values table gets `LeyAffinity`, decisions log), `SPRINT_3M.md` (M15–M19 and PR 4), `SPRINT_3B4.md` R8 note.

## 13. Decisions to lock

| # | Decision | Recommendation | Alternatives |
|---|---|---|---|
| L1 | One concept | ✅ Decided: ley points and resonance are one thing | — |
| L2 | Shape of the concept | A list of ley points with shapes (`point`, `area`, `line`, `all`); a ley line is a line-shaped ley point; compiled to a per-cell lookup | Separate points and lines; a per-cell text layer |
| L3 | Overlaps | Strongest ley point wins the cell; no stacking | Sum (capped); first listed |
| L4 | Map-wide energy | Dropped (use areas, or `all` sparingly) | Keep a map-wide profile |
| L5 | Who benefits and how | ✅ Decided in principle: it depends on the character. Recommended mechanism: one ley affinity per combat profile, modifiers per power, using the condition vocabulary | Bonus by ability tag; same bonus for all; several affinities |
| L6 | Channeling as a condition | Derived each tick from position, shown and applied as an active condition, never stored | Its own pipeline slot (`leyBonus`) |
| L7 | Timing | Action / hit / damage: when it resolves; cooldown: when its tick is reached; budgets: start of the round | Everything at the start of the round; everything at resolution |
| L8 | Starting affinities | Ravager, Marksman, Adept, Mender, Warden, Strider (§5.1) | Fewer to start (e.g. Ravager, Marksman, Adept) |
| L9 | No affinity | Ley energy does nothing for that combatant (Grunts by default) | Everyone gets a small default |
| L10 | Aspects | Aspected points act as raw for everyone, +1 power for abilities sharing the aspect | Matching-only; character attunement; flavour only |
| L11 | Aspect list | Keep the 13 names already accepted; ship content with two or three | A shorter list |
| L12 | High-power effects | `channeled` block on abilities replaces `resonanceScaling` | Keep `resonanceScaling`; drop threshold effects |
| L13 | Requires Channeling | A `requiresChanneling` flag (planning rejects the ability unless the queue ends on a ley cell; wasted at resolution if not Channeling) | Not in 3M.5 |
| L14 | Classes | Affinity is a profile value; "abilities over classes" revisited with progression | Introduce classes now |
| L15 | AI | Prefer the strongest reachable ley cell on ties; use `channeled` abilities | No ley awareness until 3D.2 |

## 14. Open questions for this spike

1. **Numbers.** Is +1 per power right for each affinity? Power 3 Ravager is +3 melee damage on a d8-d10 weapon die, roughly a 50% boost; power 3 Marksman is +3 to hit, 15 percentage points. Probably fine as a start; worth a scenario sweep.
2. **Do ley points ever hurt?** Old resonance had "no penalties, only bonuses" (a logged decision). Keep it? An aspect that harms the wrong kind of character (holy energy burning undead) would be a natural later addition through `damageTaken` with tags.
3. **Should enemies' ley use be visible during planning?** Their affinity is on their profile, so the client could show what a goblin would get on a node. Lean: yes, it's public information like the map; hiding it is 3C.
4. **Strider and Warden as budget and defence affinities:** do they make holding a node too strong (a Warden on power 3 is +3 Dodge)? Maybe cap per-power defensive bonuses lower.
5. **Line shapes and diagonals:** a `line` with diagonal segments covers a staircase of cells; does that read well on the canvas, or should lines be cardinal-only?
6. **Name.** "Affinity" vs "attunement" vs "ley style". "Affinity" is used here; settle before it reaches the UI.
