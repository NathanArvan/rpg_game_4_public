# Ley Points — Design Spike (Slice 3M.5)

> **Status:** ✅ **Built (2026-12-05, `SPRINT_3M.md` PR 4)**; locked 2026-12-05, started 2026-11-27. §13 records every decision. Numbers are placeholders, tuned over time. Implementation notes: Channeling is one derived condition entry **per affinity** (same id and name), because one modifier set has one attack-kind filter; a modifier's attack kind now filters damage dealt too (Ravager's "melee damage"); a `requiresChanneling` ability is wasted whenever its channeled effects don't trigger; aspects are a code list in Rules sent on every map.
>
> **Decided:**
> - **One concept, not two.** Ley points and resonance merge into a single idea: places on the map where ley energy surfaces and affects characters and abilities. 3M.5 builds **ley points** only.
> - **Ley lines come later.** "Ley lines" is reserved for a later roadmap idea: the world's magic is connected, so a change at one ley point affects others (§10). A ley point can still be *shaped* like a line (`line` shape, §4), but that's just a shape.
> - **Characters use ley energy in different ways.** A character's **ley affinities** decide what ley energy does for it: damage, hit chance, cooldowns, healing, defence, movement (§5). A character can have several.
>
> **Replaces:** the Ley Points and Resonance sections of `MAGIC_SYSTEM.md` (that doc keeps its history and the deferred internal-sources section), `SPRINT_3M.md` M15–M19, and the `resonanceBonus` / `leyBonus` placeholders. See §12 for what changes where.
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
| **Reuses what exists** | Conditions already model "modifiers on a combatant" (accuracy, dodge, damage dealt and taken, movement, AP). Ley energy feeds that model, not a parallel one |
| **Fits the tick model** | Applies at a clear moment (after the tick's Movement, like the old Channeling), no new phase |
| **Can change later** | 3D.4 wants volatile ley points, shifting energy and ley lines. The data shape has to allow ley points to move, grow, change strength or aspect mid-fight, even if nothing changes in 3M.5 |
| **Cheap to author** | Maps are hand-written files |

---

## 3. The concept

**A map has a list of ley points. A ley point is a set of cells where ley energy surfaces, with a `power` and an optional `aspect`.**

- **Shape:** a single cell, an area, a line of cells (along a river, a road, a temple wall) or the whole map (§4). The shape only decides which cells it covers; the rules are the same for all.
- **Power** 1–3: how much energy surfaces there.
- **Aspect** (optional): what kind of energy (flame, stone, holy, death, …, §7.1). A ley point with no aspect is **raw** energy.
- A combatant standing on any cell of a ley point is **Channeling** it (§6).
- Each ley point has an id, so 3D.4 can move or change one, and so ley lines can later connect them.

The rules engine reads a **per-cell lookup** (§3.1), compiled from the list when the encounter starts. That keeps rules, pathfinding and display simple, while the list keeps each ley point's identity for authoring and for 3D.4.

Options considered: separate ley point and ley line objects with interaction rules (deferred: that's the later ley lines idea, §10); a per-cell text layer like `heights` (no identity per ley point; can be added later as an authoring shortcut that compiles to the same list).

### 3.1 Overlaps

Two ley points can cover the same cell. What the cell carries depends on their aspects:

| Overlap | Result |
|---|---|
| Two raw ley points, or two of the same aspect | The stronger one wins (higher power; ties go to the one listed first in the map file). No stacking |
| Two **opposed** aspects (§7.1, e.g. life and death) | The stronger one wins, as above. The weaker aspect isn't there at all |
| Two different aspects that aren't opposed (e.g. life and flame) | Both are there, each with its own power |

So a compiled cell has:

- **`power`**: the highest power of any ley point there. This is the raw energy everyone's affinities use.
- **`aspects`**: each aspect there, with its power.

Example: a cell with life 2 and flame 3 has power 3. Affinities count it as power 3; a life ability counts it as 2 + 1 = 3, a flame ability as 3 + 1 = 4 (§7).

### 3.2 Map-wide energy

The old resonance profile made a whole map "flame 2". **Dropped as a separate thing.** A map that should feel fiery gets several flame ley points, or one big area. The `all` shape (§4) exists but is used sparingly: energy everywhere isn't a positional decision.

## 4. Map format

```jsonc
"leyPoints": [
  { "id": "heart",  "shape": "point", "at": [12, 9],  "power": 3 },                         // raw, one cell
  { "id": "forge",  "shape": "area",  "at": [4, 15],  "radius": 1, "power": 2, "aspect": "flame" },
  { "id": "river",  "shape": "line",  "path": [[0, 6], [9, 6], [14, 11]], "power": 1, "aspect": "water" }
]
```

| Shape | Cells | Notes |
|---|---|---|
| `point` | the one cell `at` | |
| `area` | every cell within Chebyshev `radius` (1–3) of `at` | the old ley point with a radius |
| `line` | the cells along the `path` waypoints, joined with straight Chebyshev segments | diagonal segments cover a staircase of cells; floor cells only (walls on the way are skipped) |
| `all` | every floor cell | used sparingly (§3.2) |

- Ids are unique within the map and appear in tooltips, the feed and 3D.4 events.
- Validation in `MapCatalog`: power 1–3, a known aspect, cells on the map, at least one floor cell per ley point.
- Copied into `encounter:map:{encounterId}` as `leyPoints` (list) when the encounter starts, and sent on `MapDto.LeyPoints`. The per-cell lookup is rebuilt from it wherever it's needed (Rules, client), so 3D.4 only ever changes the list.

## 5. What ley energy does: affinities

**Each combat profile has a list of ley affinities (zero or more). An affinity is a small, named bundle of modifiers that scale with the power of the ley energy the combatant is Channeling. Channeling works like a condition that the resolver puts on and takes off as people move.**

```jsonc
// server/src/RpgGame.Api/Ley/affinities.json  (a catalog, like conditions.json)
{
  "id": "ravager", "name": "Ravager",
  "description": "Ley energy floods your strikes: +1 melee damage per power.",
  "perPower": { "damageDealt": 1, "attackKind": "melee" }
}
```

- `perPower` uses the **condition modifier vocabulary** (`SPRINT_3B4.md` C3: `accuracy`, `dodge`, `attackKind`, `damageDealt`, `damageTaken`, `movement`, `ap`, `periodic`), multiplied by the power. Two new fields, which only affinities use at first: `cooldownReduction` (rounds off an ability used while Channeling, min cooldown 1) and `healingDone` (flat + to heals).
- Channeling becomes **one active condition** with the summed modifiers of all the combatant's affinities, named after them ("Channeling: Ravager, Marksman +2"). Everything that already reads conditions (`ConditionMath`, the hit check, damage dealt and taken, the tracker's condition chips, the round timeline's roll details) shows and applies it with no new code paths. It's never stored in the conditions hash: it's derived from position (§6).
- **Affinities** is `leyAffinities` (a list of ids) in `profiles.json`, with a battle-preset override like the other values. **No affinities = ley energy does nothing for you.** Grunts have none, which makes ley points a party advantage unless the GM gives enemies some.

### 5.1 Several affinities

- Each affinity's modifiers are worked out separately and then added up. Two affinities that change the same thing add together (Ravager + Warden on power 2: +2 melee damage, +2 Dodge).
- Total cooldown reduction is capped at −2 whatever its source, and a cooldown never goes below 1.
- The same affinity can't be listed twice (catalog validation).
- One chip, one condition; its tooltip lists each affinity's part.

### 5.2 Starting affinities

| Affinity | Per power | Plays like | Shipped profile (proposal) |
|---|---|---|---|
| **Ravager** | +1 melee damage | Brawler who wants to fight *on* the ley point | Bruiser, Brute |
| **Marksman** | +1 ranged accuracy | Shooter who wants a ley point with sight lines | Scout |
| **Adept** | −1 cooldown on abilities used while Channeling (max −2), min 1 | Caster who cycles abilities faster | Goblin Shaman (preset), a future caster profile |
| **Mender** | +1 healing done | Healer who holds a ley point behind the line | Skirmisher (has Mend) |
| **Warden** | +1 Dodge | Tank who is hard to dislodge from a ley point | (preset only, for testing) |
| **Strider** | +1 movement (budget) | Skirmisher who uses line-shaped ley points as highways | (preset only, for testing) |

All +1 per power for now, Warden and Strider included (a Warden on power 3 is +3 Dodge); tuned with play. Six is enough to show the range (offence, accuracy, cooldowns, healing, defence, mobility) without designing a class system. Shipped profiles start with one each; a preset gives someone two to test stacking.

Options considered: a bonus by ability tag (old resonance: only casters benefit); the same bonus for everyone (rules out "different characters"); one affinity per character (simpler, but less build variety).

## 6. Channeling: when it applies

Same timing as conditions (`SPRINT_3B4.md` C6), worked out from where you stand.

| What the affinity changes | Based on where you stand | Why |
|---|---|---|
| Hit chance, Dodge, damage dealt and taken, healing done | **when the action or attack resolves**: after the tick's Movement for Attack-phase actions; at the step for reactions | Stepping off the ley point in tick 1 means no bonus in tick 1 (`MAGIC_SYSTEM.md`'s counterplay, kept) |
| Cooldown reduction | when the ability's tick is reached (where the cooldown starts) | Same moment the cooldown is set today |
| Budgets (movement, AP) | **at the start of the round** (planning) | Budgets never change mid-plan (C6); "start the round on the ley point" is readable |
| Periodic effects (if an affinity ever has one) | at end of round, where you stand then | Like periodic conditions |

- Recomputed by the resolver after every tick's Movement phase (and at each movement step for reactions), the old `recompute_channeling()`.
- **Any number of combatants** can Channel the same ley point. Ley points aren't owned; holding one means keeping enemies off it.
- Downed, Stable or Dead combatants don't Channel.
- **Planning preview:** the client works it out for where the queued moves end, and shows it on the action bar and ability tooltips ("Channeling Heart: +3 melee damage").

## 7. Aspects

Aspect is what makes one map's ley energy feel different from another's: a flame forge, a holy shrine, a death-soaked crypt.

**An aspected ley point works as raw energy for everyone, and counts as one power higher (max 4) for abilities that share its aspect.** "Shares its aspect" = an ability with that tag. Basic attacks have no aspect. With overlaps (§3.1), a matching ability uses the higher of the cell's power and its aspect's power + 1.

- Every ley point is useful to every affinity, so aspect never makes a ley point worthless to half the party (which the old attuned-only rule did).
- Aspect still matters to builds: a fire caster on a flame forge gets more out of it than anyone else.
- It keeps ability tags meaningful without a per-ability scaling table.

Options considered: aspected points help only matching abilities (martial affinities can't use them); aspect matches a character attunement instead of ability tags (a second profile field for bonuses; but see §10.2 for character aspects that *suffer*); aspect as flavour only.

### 7.1 The aspect list and opposed pairs

Twelve aspects: the names `AbilityCatalog` accepts today, minus `shadow` (no ability uses it). The list is data-extensible.

| Opposed pair | |
|---|---|
| life ↔ death | death covers undeath |
| holy ↔ unholy | |
| order ↔ chaos | |
| flame ↔ water | |
| wood ↔ metal | |
| stone ↔ wind | |

Opposed pairs decide overlaps (§3.1) and, in 3D.4, what harms a character (§10.2). Content in 3M.5 only needs two or three aspects.

### 7.2 Aspect effects at high power (the old threshold effects)

Firebolt's `resonanceScaling` (ember at 2, Burning at 3) was the old way to make strong energy *do* something, not just add numbers.

**`resonanceScaling` is replaced by an optional `channeled` block on an ability: extra effects it gains when its user is Channeling ley energy of at least some power that shares one of its aspects.**

```jsonc
"channeled": { "minPower": 3, "aspect": "flame",
               "effects": [ { "kind": "apply_condition", "condition": "burning", "duration": 2 } ] }
```

- It reuses ordinary ability effects (here `apply_condition`, resolved as the ability's own are). No new resolver structure.
- `minPower` counts the aspect +1 (Firebolt on a flame 2 ley point counts as 3).
- `aspect` optional: without it, any ley energy of that power counts.
- **Requires Channeling:** a `requiresChanneling` flag (the old "power plays"). Planning rejects the ability unless the queue ends on a ley cell; at resolution it's wasted if its user isn't Channeling. Its main effects go in the `channeled` block.
- `ember` (a cell effect) waits for cell effects (3D.4 / 4.1).

## 8. Display

- **Background canvas** (`SPRINT_3M.md` M2): each ley cell gets a soft glow, colour by aspect (white for raw), intensity by power. Line-shaped ley points draw as a continuous flowing band along their staircase of cells. A cell with two aspects blends or stripes both colours. A small id label on hover.
- **Cell tooltip:** "Heart — raw ley energy, power 3"; "Forge — flame, power 2 · Grove — life, power 1".
- **Planning:** the action bar shows what the selected character would get where its queued moves end ("⚡ Channeling Heart (Ravager): +3 melee damage"); ability tooltips include `channeled` effects when they'd apply. Hovering a ley cell while planning shows that character's bonus there.
- **Enemies' ley use is visible:** their affinities are public, like the map, so tooltips can show what a goblin would get on a ley point. Revisited in 3C (hidden information).
- **Tracker and tokens:** Channeling shows as a condition chip (a distinct ⚡ style), live during playback as people step on and off.
- **Feed and timeline:** the bonus appears like any condition modifier ("+3 Channeling" in the roll details). Feed lines don't name Channeling every tick.
- **Class traits use the same pattern (H2.1, `SPRINT_H2_1.md` T3–T4).** Always-on (kind-2) traits are derived, never-stored conditions with id `trait`, read by `ConditionMath` beside Channeling's. They're reported apart too: `AttackRoll.TraitAccuracy` / `TraitDodge` and `AttackOutcome.TraitDamage`, each with the trait's name, or "traits" for several. The feed adds them after Channeling's share, e.g. "for 4 damage (-1 Last Stand)". Damage taken layers conditions, then Channeling, then traits.
- **Fog (3C.1):** ley points are always visible, as before.

## 9. Enemy AI (3M.5 minimum)

- A combatant with affinities prefers, among equally good destination cells, one with the strongest ley energy it can reach (the same kind of tie-break as high ground).
- Uses `channeled` abilities when the condition is met.
- Holding and denying ley points on purpose is Tier 2 / 3 (3D.2–3D.3), as before.

## 10. Later (3D.4, shape only)

Nothing changes mid-fight in 3M.5, and ley energy only helps. The data must allow what comes in 3D.4.

### 10.1 Change during the fight, and ley lines

- Ley points have ids and live in the per-encounter Redis map entry, so a later rule can **move** a ley point (old drift), change its **power** for a while (surge), switch it **off** for N rounds (depletion, eruption), change its **aspect**, or **add** a new one (fire spreading leaves flame energy, a mass death leaves death energy, a cleric consecrates ground).
- All the old volatility behaviours and the "changing resonance" triggers become "a change to a ley point", one mechanism. Whether changes are scheduled (announced a round ahead), triggered (by use, deaths, fire), or both, is for 3D.4.
- **Ley lines:** the world's magic is connected, so ley points are linked and a change at one spreads to others (draining a node weakens its neighbours; corrupting one turns the next). Designed with 3D.4; it's a set of links between ley point ids plus rules for how changes travel along them.
- The client already recompiles the per-cell lookup from the list (§4), so a change is one more broadcast of the list.

### 10.2 Ley points that harm

This reverses the logged "no penalties, only bonuses" decision, from 3D.4.

- A combatant can have **aspects** of its own (a profile value, e.g. an undead has `death`, a fire elemental `flame`).
- Channeling a ley point whose aspect is **opposed** to one of yours (§7.1) harms you: mostly a **debuff** (a harmful condition applied while you stand there, through the same derived-condition mechanism as Channeling), rarely damage (a periodic effect).
- What each aspect does to its opposites is data on the aspect. Whether your own aspects also give a bonus on matching ley points is for 3D.4.

## 11. Roadmap impact

- **"Classes."** The Design Decisions Log says *abilities over classes*, and character stats and progression are deferred until after 3C. Affinities are **combat profile values**, hand-authored like `conditionResist` or `opportunityAttacks`. When progression is designed, affinities become something a character picks or earns, and that's where a "class" can come in if it's wanted. Log affinities as a profile value now, and revisit "abilities over classes" with progression.
- `MAGIC_SYSTEM.md`'s deferred **internal magic sources** (pact, body, cognitive, harmonic) are the same question: how characters connect to ley energy differently. Affinities are the minimal answer; those ideas become candidates for richer affinities later.
- **3M.5** is retitled *Ley Points* in the roadmap. Its PR (PR 4 in `SPRINT_3M.md`) is rewritten from this doc.
- **3D.4** keeps volatility and changing energy, re-expressed as changes to ley points, and gains **ley lines** (linked ley points) and **character aspects** with ley points that harm (§10).
- **3C** (hidden information) revisits whether enemies' affinities are visible.

## 12. What it touches (sketch, for sizing)

**Rules:** `BattleMap.Ley` (list) and a per-cell lookup (power + aspects, with the overlap rules); the opposed-pairs table; `AffinityDefinition` (`perPower` modifiers); `CombatProfile.Affinities`; Channeling computed after Movement and at reaction steps, summed over affinities into one `ActiveCondition` read through `ConditionMath`; new modifiers `cooldownReduction` (total cap −2), `healingDone`; the aspect +1; `AbilityDefinition.Channeled` and `RequiresChanneling` (and its `PlanValidator` rule, with shared cases in `contracts/plan-validation-cases.json`); remove the `resonanceBonus` / `leyBonus` slots (Channeling arrives through the condition modifiers instead); `EnemyAi` tie-break.

**Api:** `Ley/affinities.json` + `AffinityCatalog`; aspects and opposed pairs as data; `profiles.json` `leyAffinities` and the preset override; snapshot on the profile JSONB (migration, model snapshot only); `MapCatalog` `leyPoints`; Redis map entry and `MapDto.LeyPoints`; `AbilityCatalog`: `shadow` removed, `channeled` / `requiresChanneling` replace `resonanceScaling` (Firebolt's data rewritten; its tests updated).

**Client:** canvas glow and bands; tooltips; Channeling preview on the action bar and ability tooltips (own and enemies'); condition chip style; `requiresChanneling` in `plan-queue.ts`.

**Docs:** `MAGIC_SYSTEM.md` (point its Ley Points / Resonance sections here), `GAME_DESIGN.md` §"Environmental Magic" (rewritten), `ABILITIES.md` (damage pipeline slots, A12), `ROADMAP_STRATEGIC.md` (3M.5 retitled, 3D.4 additions, Redis contract, Combat Profile Values table gets `LeyAffinities`, decisions log: affinities, "no penalties" reversed from 3D.4), `SPRINT_3M.md` (M15–M19 and PR 4), `SPRINT_3B4.md` R8 note.

## 13. Decisions (locked 2026-12-05)

| # | Decision | Locked |
|---|---|---|
| L1 | One concept | Ley points and resonance are one thing |
| L2 | Shape of the concept | A list of ley points with shapes (`point`, `area`, `line`, `all`), compiled to a per-cell lookup. "Ley lines" (linked ley points, changes spreading between them) come later, in 3D.4 |
| L3 | Overlaps | Same aspect, raw + raw, or opposed aspects: strongest wins, no stacking. Different, non-opposed aspects: both present, each with its power. The cell's raw power is the highest there |
| L4 | Map-wide energy | No separate map-wide profile; the `all` shape is used sparingly |
| L5 | Who benefits and how | Ley affinities on the combat profile, **several allowed**; modifiers per power in the condition vocabulary, summed across affinities |
| L6 | Channeling as a condition | Derived from position, shown and applied as one active condition, never stored |
| L7 | Timing | Action / hit / damage: when it resolves; cooldown: when its tick is reached; budgets: start of the round |
| L8 | Starting affinities | Ravager, Marksman, Adept, Mender, Warden, Strider (§5.2), all +1 per power |
| L9 | No affinities | Ley energy does nothing for that combatant (Grunts by default) |
| L10 | Aspects | Aspected points act as raw for everyone, +1 power (max 4) for abilities sharing the aspect |
| L11 | Aspect list | Twelve: flame, stone, water, metal, wood, wind, holy, unholy, death, life, order, chaos (`shadow` dropped). Opposed pairs in §7.1. Content ships with two or three |
| L12 | High-power effects | `channeled` block on abilities replaces `resonanceScaling` |
| L13 | Requires Channeling | A `requiresChanneling` flag: planning rejects the ability unless the queue ends on a ley cell; wasted at resolution if not Channeling |
| L14 | Classes | Affinities are a profile value; "abilities over classes" revisited with progression |
| L15 | AI | Prefer the strongest reachable ley cell on ties; use `channeled` abilities |
| L16 | Harm | From 3D.4: combatants have aspects; a ley point of an opposed aspect mostly debuffs them, rarely damages. 3M.5 is bonuses only |
| L17 | Visibility | Enemies' affinities and what they'd get are visible at planning; since 3C (SPRINT_3C V10) only for the enemies you see: in a fogged encounter an unseen enemy's row (and its Channeling) isn't sent |
| L18 | Line cells | Diagonal line segments cover a staircase of cells |
| L19 | Name | "Affinity" |

## 14. Answered questions

1. **Numbers:** +1 per power for every affinity as a start (power 3 Ravager ≈ +50% on a d8–d10 die; power 3 Marksman = +15 points to hit). Tuned over time.
2. **Do ley points ever hurt?** Yes, from 3D.4, mostly as debuffs (L16, §10.2).
3. **Enemies' ley use visible?** Yes, until 3C (L17).
4. **Warden and Strider too strong?** Plain +1 per power for now; watch it in play.
5. **Diagonal lines:** a staircase of cells (L18).
6. **Name:** "affinity" (L19).
