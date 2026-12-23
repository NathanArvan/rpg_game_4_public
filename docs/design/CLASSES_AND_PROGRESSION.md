# Classes & Progression — Design (H2.0)

> **Status:** ✅ Locked 2026-12-22. Decisions with a Q-number were settled in `ROADMAP_STRATEGIC.md` (Horizon 2 Decisions); the rest were proposed in the draft and confirmed the same day, with three changes from the draft: the classes' level-1 trait hooks are built in H2.1 (CP7), injuries are softer (−10% max HP, CP14) and respec costs currency (CP13). The decisions are locked; the **numbers** (base values, growth, XP, injury size) and the **class tables** are starting points, tuned in Quick Battle without reopening the doc. Change a decision here, with a note, if implementation shows it doesn't work.
>
> **Builds on:** `GAME_DESIGN.md` (Character Design Philosophy), `ABILITIES.md` (abilities as data, A2 loadouts, which this doc replaces for characters), `LEY_LINES.md` (affinities), `DEFEAT_AND_INCAPACITATION.md` (falling), the combat profile model (`CombatProfiles/profiles.json`, `EncounterCombatant.Profile` snapshots).
>
> **Feeds:** `ITEMS.md` (proficiencies, equipment in the build), `WORLD_MAP.md` (rest, injuries, XP sources, party size), `ENEMY_AI.md` (more abilities, traits), sprint docs for H2.1 (classes) and H2.5 (XP & level-up).

---

## Goal

A player's character is a **class at a level**, plus the **choices** made while levelling, plus (from H2.3) **equipment**. From these the server builds the same combat profile the rules engine has used since 3B.1, and snapshots it on the combatant when a battle starts. The rules engine never learns what a class is.

```
class definition ─┐
level ────────────┤
choices ──────────┼──► CharacterBuild ──► CombatProfileValues ──► EncounterCombatant.Profile (snapshot) ──► RoundResolver
equipment (H2.3) ─┤
injuries ─────────┘
```

What this has to deliver:
- Five or six classes that feel different at level 1 and grow apart as they level.
- A choice every two levels so two characters of the same class can differ.
- A path from level 1 to about 10 over roughly 27 battles.
- No changes to `RpgGame.Rules` for the framework itself. Some passive traits need small rule hooks (CP7), which are optional and can come later.

---

## What exists today

- **Combat profiles** (`profiles.json`): Bruiser, Skirmisher and Scout for the party; Grunt and Brute for enemies. They hold every value the engine reads: hp, move, speed, melee / ranged accuracy, dodge, damage die, AP, vision, perception, condition resist, opportunity attacks, abilities, ley affinities.
- **24 abilities** (`abilities.json`), all built from existing effect kinds (attack, heal, move, apply_condition, hide, modify_incoming, redirect), including four prepared reactions.
- **6 ley affinities** (`Ley/affinities.json`): Ravager, Marksman, Adept, Mender, Warden, Strider.
- **`Character`** has `CombatProfile` (a preset id) plus unused D&D fields (`Race`, `Class`, `Level`, `BaseStats`, `MaxHp`, `CurrentHp`).
- **Snapshots**: a combatant's whole profile, abilities included, is copied in when it's created. Quick Battle presets already override single values and set `startHp`.

---

## Decisions

### CP1. No core stats ✅ (Q1)

Class base values + per-level growth + equipment produce the combat profile directly. There is no Power / Speed / Precision layer. The six-stat model stays in `DESIGN_SPIKE.md` D4 and the archived roadmap for reference only.

### CP2. What a class is ✅ (Q2)

A class is a JSON entry in a new catalog, `server/src/RpgGame.Api/Classes/classes.json`, loaded and validated at startup by a `ClassCatalog`, the same way as profiles, abilities and maps. It holds:

| Part | What it is |
|---|---|
| `base` | Level-1 values for every combat profile field (same names as `profiles.json`) |
| `perLevel` | Values added at every level after 1 (usually HP only) |
| `levels` | What each level 2–10 grants: fixed gains (values, abilities, traits) and/or a **choice** |
| `abilities` | Level-1 abilities (ids from `abilities.json`) |
| `traits` | Level-1 passive traits (ids from a trait catalog, CP7) |
| `leyAffinities` | Affinity ids (CP8) |
| `proficiencies` | Weapon and armour categories it uses well (CP9) |
| `role`, `description` | Text for the class picker |

Sketch (Ranger, trimmed):

```jsonc
{
  "id": "ranger", "name": "Ranger", "role": "Ranged damage, control at a distance",
  "base": { "hp": 14, "move": 6, "speed": 11, "meleeAccuracy": 0, "rangedAccuracy": 2, "dodge": 12,
            "damage": "d6", "ap": 5, "visionRange": 10, "perception": 2 },
  "perLevel": { "hp": 2 },
  "abilities": ["twin_shot", "mark"],
  "traits": ["keen_eyes"],
  "leyAffinities": ["marksman"],
  "proficiencies": { "weapons": ["ranged", "light"], "armour": ["light", "medium"] },
  "levels": {
    "2":  { "choice": ["dash", "entangle", "pinning_shot"] },
    "3":  { "gain": { "abilities": ["overwatch"], "rangedAccuracy": 1 } },
    "4":  { "choice": ["twin_shot_2", "mark_2", "trait:steady_aim"] },
    "5":  { "gain": { "move": 1, "dodge": 1 } },
    "6":  { "choice": ["hide", "haste", "affinity:strider"] }
    // … 7–10
  }
}
```

The catalog check stops the API at startup, naming the class, for: unknown ability, trait or affinity ids; a choice with fewer than 2 or more than 3 options; a level outside 2–10; an upgrade whose base ability the class can't have by that level (CP5).

### CP3. Level structure: about 10 levels, a choice every two ✅ (Q3, Q5)

Every class uses the same rhythm, so levelling reads the same whichever class you play:

| Level | Fixed | Choice (1 of 2–3) |
|---|---|---|
| 1 | Base values, 2 abilities, 1 trait | — |
| 2 | +HP | **Choice A** |
| 3 | +HP, 1 ability, +1 primary accuracy | — |
| 4 | +HP | **Choice B** |
| 5 | +HP, class milestone (AP, move or dodge; per class) | — |
| 6 | +HP, +1 primary accuracy | **Choice C** |
| 7 | +HP, 1 ability | — |
| 8 | +HP, +1 dodge | **Choice D** |
| 9 | +HP, +1 primary accuracy | — |
| 10 | +HP | **Choice E** ("capstone") |

So a level-10 character has 5 fixed abilities (2 + level 3 + level 7, plus any picked), 5 choices made, +3 primary accuracy, +1 to +2 dodge, and roughly double its level-1 HP. The rest of the progression is fixed (Q3). Subclass branches can come later by adding choice options that unlock further options.

### CP4. What a choice can offer ✅

A choice option is one of:
- **An ability**: `"entangle"`.
- **An ability upgrade**: `"twin_shot_2"` (CP5).
- **A trait**: `"trait:steady_aim"` (CP7).
- **A second ley affinity**: `"affinity:strider"` (CP8; at most one extra affinity per character).

Each option shows its full effect in the level-up screen, worded with the same helpers as ability tooltips.

### CP5. Ability upgrades are separate abilities ✅

An upgraded ability is its own entry in `abilities.json` with `"upgrades": "twin_shot"`. When the build adds it, it **replaces** the base ability in the loadout. This needs no new engine concept: the engine sees one ability with its own numbers, cooldown and id. Naming: base id + `_2`; display name "Twin Shot II". An upgrade can change any field (damage, range, cooldown, count, extra effects). The check: an upgrade must come at a later level than its base ability can be gained, and the base must be reachable on that path.

### CP6. Level 1 is anchored to today's profiles ✅

Level-1 values are close to today's party presets (Bruiser, Skirmisher, Scout), so existing battle presets and map content stay balanced for a **level-1 party**. Growth makes characters stronger from there, and harder world-map areas use tougher monster profiles (Q22: fixed, hand-tuned encounters). One consequence: enemy profiles need a ladder of strength (for example Grunt → Veteran → Elite versions) for later areas. That's content for `WORLD_MAP.md` / encounter definitions; it doesn't change monster profiles' format (Q7).

**Accuracy against dodge is the sensitive scale.** Hits are d20 + accuracy ≥ dodge, so +3 accuracy by level 9 is about 15 percentage points. Growth stays small on accuracy and dodge; HP carries most of the power curve, which also suits HP carrying over between battles (Q10).

### CP7. Passive traits: three kinds; signature hooks in H2.1 ✅

A trait is a catalog entry (`Classes/traits.json`) of one of four kinds:

1. **Profile modifier**: adds to profile values at build time (`"visionRange": 2, "perception": 1`). Applied once, never reaches the engine as a trait. Cheapest.
2. **Always-on modifier**: a condition-style modifier that's always active (for example +2 damage with `melee` attacks, −1 damage taken from `ranged`). Built as a derived, never-stored condition with id `trait`, exactly like Channeling (`LEY_LINES.md` L7), so `ConditionMath` already knows what to do with it and the feed can name it. Needs one small engine change: the combat profile carries a list of always-on modifiers.
3. **Rule hook**: a named trait the resolver checks in one specific place (for example "Stabilize costs 1 AP", "+2 more ambush accuracy", "Channeling power +1"). Each hook is code in `RpgGame.Rules`, with a scenario test, just like a new effect kind.
4. **World trait** (added with `WORLD_MAP.md`, 2026-12-22): acts outside battle, applied by the Api with a battle's result or on the world map (the Mystic's *Tend Wounds*). Never reaches the engine.

**In H2.1:** kinds 1 and 2, plus the hooks for every class's **level-1 (signature) trait**, so each class feels right from its first battle: Reaver's *Bloodlust*, Rogue's *Ambusher*, Mystic's *Field Medic* and Arcanist's *Ley-Touched* (Vanguard's *Steadfast* and Ranger's *Keen Eyes* are kind 1). Hook traits gained at later levels (marked 🔧 in the class tables) use the stand-in in brackets until their hook is built, one small PR each. Kind 2 adds a list of always-on modifiers to `CombatProfile` (decided 2026-12-22).

### CP8. Ley affinities come from the class ✅ (Q2)

Each class has one affinity, and every affinity belongs to one class (below). A level-6 choice can add a second one, which `LEY_LINES.md` already allows ("several allowed"). Profiles keep `leyAffinities` for monsters.

### CP9. Proficiencies ✅ (Q2)

Weapon categories: **light** (daggers, short swords), **heavy** (two-handed, axes, maces), **shield** (an armour-slot pairing; see `ITEMS.md`), **ranged** (bows, crossbows, thrown), **focus** (wands, staves: spell implements). Armour categories: **light**, **medium**, **heavy**. Each class lists what it's proficient in. Off-proficiency equipment can still be worn, with −2 accuracy (weapon) or −2 Dodge (armour) (`ITEMS.md` IT3). Until H2.3, a class's `base.damage` stands in for its trained weapon; from H2.3 the equipped weapon's die replaces it (Q14).

### CP10. The build function ✅

`CharacterBuild` (Api layer, `Progression/`, pure and unit-tested) turns a character into `CombatProfileValues`, in this order:

1. The class's `base`.
2. `perLevel` × (level − 1).
3. Each level's fixed `gain` up to the character's level.
4. The character's choices (abilities, upgrades replacing their base, traits, affinity).
5. Traits of kind 1 (profile modifiers).
6. Equipment (H2.3): weapon, armour, trinket, with off-proficiency penalties (`ITEMS.md` IT2–IT4).
7. Injuries (CP14), which lower max HP last.

The resulting profile's `profileId` / `profileName` become the class id and "Ranger 3", so the tracker and feed show the class and level. Ability and condition definitions are copied in exactly as today (snapshot rule, `ABILITIES.md` A2). The function takes a list of `(class, levels, choices)` entries with one entry for now, which leaves room for multiclassing (Q4) without building it.

### CP11. Character storage ✅

`Character` gains: `ClassId`, `Level`, `Xp`, `Choices` (JSONB: level → option id), `Injuries` (int), and keeps `CurrentHp`. It drops `Race`, `BaseStats` and the D&D meanings of `Class` / `Level`, and `MaxHp` (always derived) and `CombatProfile` (replaced by the class). Migration: existing characters get a class from their old profile (bruiser → Reaver, skirmisher → Vanguard, scout → Ranger) at level 1 with full HP. They're test data, so this only needs to not break.

Character creation becomes: name + class → a level-1 character at full HP. Who's in the party and how many characters a user can have go in `WORLD_MAP.md` (party, Q9).

### CP12. Experience ✅ (built in H2.5)

- **Source:** each encounter definition gives a fixed amount (Q22): standard battle 100, hard 150, boss 300. Events can give XP too (`WORLD_MAP.md`).
- **Who gets it:** every party member who **took part** in the battle, including those who fell (no death spiral on top of the injury). Characters left out of the battle get nothing.
- **Thresholds:** XP to the next level is 200 at level 1, rising by 25 per level (200, 225, … 400). Reaching level 10 takes 2,700 XP, about **27 standard battles**: 2 per level early, 4 late (Q5).

| Level | XP for next | Total to reach |
|---|---|---|
| 1 → 2 | 200 | 200 |
| 2 → 3 | 225 | 425 |
| 3 → 4 | 250 | 675 |
| 4 → 5 | 275 | 950 |
| 5 → 6 | 300 | 1,250 |
| 6 → 7 | 325 | 1,575 |
| 7 → 8 | 350 | 1,925 |
| 8 → 9 | 375 | 2,300 |
| 9 → 10 | 400 | 2,700 |

### CP13. Levelling up and respec ✅ (Q8)

- XP is added when the battle's result is saved. A character who passes a threshold has a **pending level-up**, taken on the world map at any time outside battle (never mid-encounter). The new level's HP is added to both max and current HP.
- A pending choice must be made before the next battle starts. The UI asks, and a default (the first option) is used if the player skips it.
- **Respec (Q8):** at a town (`WORLD_MAP.md` WM8), a character can re-pick any of its choices (all at once) **for currency**; the price (probably rising with level) is set in `ITEMS.md` with the rest of the economy. The class and level never change.
- **No battle loadout:** every ability a character knows is available in every battle (about 9 at level 10). AP and cooldowns limit their use. Revisit if the ability bar gets crowded.

### CP14. Falling, injuries and HP ✅ (Q10, Q11)

- HP carries over between battles (Q10). A battle starts with the character's saved `CurrentHp`, which Quick Battle's `startHp` already supports in the engine.
- A character who is **Downed, Stable or Dead** when the battle ends survives with one more **injury** (Q11). Each injury lowers max HP by 10% of the uninjured value, rounded down (at least 1), at most 3 injuries (−30%). Falling is meant to be a setback, not a crisis: the bigger cost is the HP that carries over (Q10). They come back up with at least 1 HP.
- Resting removes all injuries and restores HP. The party can rest at any node outside battle: free in a town or at an unused safe camp, else for 1 ration (`WORLD_MAP.md` WM8). A party wipe sends the party to its last rest point (the last node it rested at, or the start; WM7), and that rest happens there, without spending a ration.
- In battle nothing changes: the bleedout rules of `DEFEAT_AND_INCAPACITATION.md` stand. "Dead" in battle now means "injured and out of this fight", and the feed's wording should say so in persistent battles.

### CP15. Monsters keep profiles ✅ (Q7)

Monster profiles are unchanged. Rival adventurer parties built from classes are a later option, and the build function would serve them as is.

### CP16. Quick Battle ✅ (Q13)

A preset combatant may give `"class": "ranger", "level": 3` and optional `"choices": { "2": "dash", … }` (default: the first option at each level) instead of `"profile"`. The existing single-value overrides (`hp`, `dodge`, …) still apply on top of the build. This is how every class gets tried in one click as soon as the catalog exists, before characters, persistence or level-up UI.

### CP17. How classes reach the enemy AI ✅

Classes add abilities but no new effect kinds (the drafts below stick to existing kinds; the few that would need one are marked ⏳ and deferred). The H2.2 scoring AI reads abilities from their data, so monsters can use any class ability without AI changes. Always-on trait modifiers are visible to the AI through `ConditionMath` like any condition. Rule-hook traits (CP7, kind 3) are invisible to the AI unless a consideration is added for one, which is acceptable: they're small.

---

## The classes (draft)

Six classes, one per ley affinity. Values are level 1. **Primary accuracy** is the one that grows at levels 3, 6 and 9. Abilities in *italics* are new and built from existing effect kinds; ⏳ needs a new effect kind (later); 🔧 a rule-hook trait (CP7), with its H2.1 stand-in in brackets.

Where today's profiles go: Bruiser → **Reaver** (damage) and **Vanguard** (protection), split in two; Scout → **Ranger** (shooting) and **Rogue** (stealth); Skirmisher's mix of Mend / Dash / Charge is spread across the Mystic, Rogue and Reaver.

### Summary

| Class | Role | Affinity | HP (+/lvl) | Move | Speed | Melee / Ranged | Dodge | Die | AP | Vision / Perc | Weapons · Armour |
|---|---|---|---|---|---|---|---|---|---|---|---|
| **Vanguard** | Protector, holds the line | Warden | 24 (+4) | 4 | 8 | **1** / −2 | 10 | d6 | 4 | 6 / 0 | light, heavy, shield · all |
| **Reaver** | Melee damage, charges in | Ravager | 22 (+4) | 5 | 9 | **2** / −2 | 9 | d8 | 4 | 6 / 0 | heavy, light · light, medium |
| **Ranger** | Ranged damage and control | Marksman | 14 (+2) | 6 | 11 | 0 / **2** | 12 | d6 | 5 | 10 / 2 | ranged, light · light, medium |
| **Rogue** | Stealth, ambush, poison | Strider | 14 (+2) | 7 | 14 | **2** / 1 | 13 | d4 | 5 | 8 / 3 | light, ranged · light |
| **Mystic** | Healer and support | Mender | 16 (+3) | 5 | 10 | **0** / 0 | 11 | d4 | 4 | 8 / 1 | light, focus · light, medium |
| **Arcanist** | Spells, conditions, ley power | Adept | 12 (+2) | 5 | 10 | −1 / **1** | 11 | d4 | 4 | 8 / 0 | focus · light |

Level-5 milestones: Vanguard +1 AP · Reaver +1 AP · Ranger +1 move, +1 dodge · Rogue +1 move, +1 dodge · Mystic +1 AP · Arcanist +1 AP.

### Vanguard — Warden

Trait: **Steadfast** (+25 condition resist).

| Level | Gains |
|---|---|
| 1 | Shield Bash, Intercept |
| 2 | Parry · Stoneskin · Power Strike |
| 3 | Brace |
| 4 | Battle Cry · Hamstring · trait *Unyielding* (+3 max HP per level gained so far) |
| 6 | *Shield Bash II* (d8, cooldown 2) · *Intercept II* (cooldown 1) · affinity Ravager |
| 7 | *Bulwark*: Fortified on self and every adjacent ally (auto, ally, range 1) |
| 8 | Charge · *Second Wind*: heal self d8+2 (cooldown 4) · trait *Sentinel* 🔧 (opportunity attacks +2 damage) [+1 melee accuracy] |
| 10 | *Bulwark II* (range 2, 2 rounds) · trait *Last Stand* 🔧 (bleedout +1 round for adjacent allies) [−1 damage taken] · *Taunt* ⏳ (forces the target to attack you) |

### Reaver — Ravager

Trait: **Bloodlust** 🔧 (+2 melee damage while below half HP; hook built in H2.1).

| Level | Gains |
|---|---|
| 1 | Power Strike, Charge |
| 2 | Hamstring · Battle Cry · Brace |
| 3 | Cleave |
| 4 | *Power Strike II* (+6) · *Charge II* (+5 if it ran 2+ cells) · trait *Thick-Skinned* (+6 max HP) |
| 6 | *Sunder*: melee attack + Exposed · Dash · affinity Strider |
| 7 | *Rampage*: move up to 2 cells, then strike every adjacent enemy |
| 8 | *Cleave II* (+2 damage) · Stoneskin · trait *Relentless* 🔧 (Disengage costs 1 AP; hook built in H2.1 PR 2b, `SPRINT_H2_1.md` T6) |
| 10 | *Rampage II* (3 cells, +2 damage) · trait *Executioner* 🔧 (+3 damage against targets below half HP) [+2 melee damage] |

### Ranger — Marksman

Trait: **Keen Eyes** (+2 vision, +1 perception).

| Level | Gains |
|---|---|
| 1 | Twin Shot, Mark |
| 2 | Dash · Entangle · *Pinning Shot*: ranged attack + Slowed |
| 3 | Overwatch |
| 4 | *Twin Shot II* (+2 damage) · *Mark II* (range 10, 2 rounds) · trait *Steady Aim* (+1 ranged accuracy) |
| 6 | Hide · Haste · affinity Strider |
| 7 | *Volley*: up to 3 chosen targets in range 8 |
| 8 | *Overwatch II* (range 8, +2 damage) · *Aimed Shot*: ranged attack +6 (cooldown 2) · trait *Far Sight* (+2 vision) |
| 10 | *Volley II* (4 targets) · trait *Deadeye* 🔧 (+1 more to hit from high ground) [+1 ranged accuracy] |

### Rogue — Strider

Trait: **Ambusher** 🔧 (+2 more ambush accuracy and +2 damage attacking from hiding; hook built in H2.1).

| Level | Gains |
|---|---|
| 1 | Hide, Envenom |
| 2 | Sap · Hamstring · Parry |
| 3 | Dash |
| 4 | *Envenom II* (Poisoned 3 rounds) · Mark · trait *Light-Footed* (+1 move) |
| 6 | *Backstab*: melee attack +4 (cooldown 3) · trait *Slippery* 🔧 (Disengage costs 1 AP; hook built in H2.1 PR 2b, `SPRINT_H2_1.md` T6) · affinity Ravager |
| 7 | *Vanish*: move up to 2 cells, then Hide |
| 8 | *Shadowstep* (Dash II: 5 cells) · *Garrote*: melee attack + Stunned (rest of the round) · trait *Keen Senses* (+2 perception) |
| 10 | *Vanish II* (3 cells, cooldown 1) · trait *Assassin* 🔧 (the first attack from hiding each battle deals double damage) [+2 melee damage] · *Smoke* ⏳ (Hides allies in an area: needs AoE, slice 4.1) |

### Mystic — Mender

Traits: **Field Medic** 🔧 (Stabilize costs 1 AP; hook built in H2.1) and **Tend Wounds** (world trait, CP7 kind 4: after each victory every party character heals 2 + half the Mystic's level HP; not stacked by several Mystics; `WORLD_MAP.md` WM9, built in H2.4).

| Level | Gains |
|---|---|
| 1 | Mend, Haste |
| 2 | Battle Cry · Sap · Entangle |
| 3 | *Ward*: Fortified on an ally in range 3 |
| 4 | *Mend II* (d8+3) · *Haste II* (range 5, 2 rounds) · trait *Serene* (+25 condition resist) |
| 6 | Hex · *Ward II* (2 rounds) · affinity Warden |
| 7 | *Mass Mend*: heal every ally within 2 for d4+2 |
| 8 | *Cleanse* ⏳ (removes harmful conditions: needs a `remove_condition` effect) · Stoneskin · trait *Lifeline* (+2 range on heals) 🔧 [+1 dodge] |
| 10 | *Mass Mend II* (range 3; "can revive" dropped 2026-12-23, `SPRINT_H2_1.md` K6: Miracle is the revive) · *Miracle*: heal an ally 3d6, can revive (cooldown 5) |

### Arcanist — Adept

Trait: **Ley-Touched** 🔧 (Channeling power +1, max 4; hook built in H2.1).

| Level | Gains |
|---|---|
| 1 | Firebolt, Sap |
| 2 | Entangle · Mark · Stoneskin |
| 3 | Ley Burst |
| 4 | *Firebolt II* (d10+1) · *Frost Lance*: ranged spell d6 + Slowed (`water`) · trait *Focus* (+1 ranged accuracy) |
| 6 | *Arc*: spell attack on up to 2 chosen targets, d6 (`wind`) · Haste · affinity Mender |
| 7 | Hex |
| 8 | *Ley Burst II* (range 2) · *Hex II* (cooldown 3) · trait *Wellspring* 🔧 (ley cooldown reduction cap +1) [+1 AP] |
| 10 | *Firestorm*: every enemy within 2, d8 + Burning (`flame`) · *Arc II* (3 targets, d8) |

**Content count:** about 35 new abilities (upgrades included), all from existing effect kinds except the three ⏳. About 20 traits, half of them 🔧 hooks.

---

## Slicing (for the H2.1 and H2.5 sprint docs)

- **H2.1 PR 1, classes in Quick Battle:** `ClassCatalog`, `traits.json` (kinds 1 and 2), `CharacterBuild`, the always-on modifier in Rules, Quick Battle presets with `class` / `level` / `choices`. Two or three classes to prove it. Classes become playable straight away, with no persistence yet.
- **H2.1 PR 2, class content:** all six classes and their new abilities, with a Quick Battle preset per class.
- **H2.1 PR 2b, signature trait hooks:** Bloodlust, Ambusher, Field Medic, Ley-Touched, each with scenario tests (can be split per hook).
- **H2.1 PR 3, persistent characters:** the `Character` changes and migration, creation by class, encounters built from characters' builds and saved HP.
- **H2.1 PR 4, results saved once:** HP and injuries written back exactly once, rejoin at planning, Redis AOF (roadmap H2.1 hardening items).
- **Later hooks:** one small PR per later-level 🔧 trait, in any order after PR 2b.
- **H2.5:** XP, pending level-ups and the choice screen, respec at towns.

---

## Changes to other docs when this locks

- `ABILITIES.md` A2: characters' loadouts come from `CharacterBuild`; profiles' `abilities` stay for monsters. Add `upgrades` to the ability format.
- `LEY_LINES.md`: affinities come from classes (CP8); a second affinity from a choice.
- `DEFEAT_AND_INCAPACITATION.md`: what falling means after a battle (CP14).
- `ROADMAP_STRATEGIC.md`: H2.1's PR split; mark this doc locked.
- `CLAUDE.md`: classes, traits and the build function once built.

---

## Resolved questions (2026-12-22)

1. **The six classes:** kept as drafted (Vanguard, Reaver, Ranger, Rogue, Mystic, Arcanist). Names and details stay tunable.
2. **Trait hooks:** each class's level-1 trait hook is built in H2.1; later-level hooks use stand-ins until built (CP7).
3. **Always-on modifiers:** added to `CombatProfile` (CP7 kind 2).
4. **Level-1 anchor:** like today's presets (CP6).
5. **Growth:** as drafted, tuned in Quick Battle (CP3).
6. **Ability count:** no cap, no battle loadout (CP13).
7. **Injuries:** −10% max HP each, up to 3 (CP14; draft had −20%).
8. **XP:** everyone who took part, the fallen included; benched characters get none (CP12).
9. **Respec:** costs currency (CP13; price in `ITEMS.md`), at a town (`WORLD_MAP.md` WM8).
