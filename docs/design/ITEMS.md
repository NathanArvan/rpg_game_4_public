# Items — Design (H2.0)

> **Status:** ✅ Locked 2026-12-22. Decisions with a Q-number were settled in `ROADMAP_STRATEGIC.md` (Horizon 2 Decisions); the rest were proposed in the draft and confirmed the same day, with two changes from the draft: off-proficiency equipment can be worn with a penalty (IT3, the draft had "can't equip"), and a rare Revival Draught can bring a Downed ally back up (ordinary potions can't). The decisions are locked; item stats, prices and loot amounts are starting points, tuned in play without reopening the doc. Change a decision here, with a note, if implementation shows it doesn't work.
>
> **Builds on:** `CLASSES_AND_PROGRESSION.md` (`CharacterBuild` CP10, traits CP7, proficiencies CP9, respec CP13, injuries CP14), `ABILITIES.md` (abilities as data; A1 reserved `charges`), the condition modifier vocabulary (`Conditions/conditions.json`), `SPRINT_3C.md` (what each viewer sees).
>
> **Feeds:** `WORLD_MAP.md` (chests, shops, rest nodes, the party), `ENEMY_AI.md` (scarce charges, picking items up), sprint docs for H2.3 (items & inventory) and H2.3b (items on the battlefield).

---

## Goal

Items are the second way, after levelling, that a character changes between battles, and the main reward for exploring the world map. They have to:
- change what a character can do in battle in ways the player can read at a glance;
- create scarcity that outlasts one battle (Q15), without bookkeeping the player has to do themselves;
- fit the existing models instead of adding parallel systems. Equipment works like a trait you wear, and consumables and item powers are abilities.

---

## What exists today

- Every combatant has **one damage die** (`BaseDamage`), used by its basic melee attack, its basic ranged attack, opportunity attacks and every ability whose damage is `"weapon"`. The resolver already has an unused `weaponBonus` slot in its damage pipeline.
- **Basic ranged attacks have unlimited range** (a Horizon 1 tuning default). In fog, what you can target is limited by what you see.
- The ability schema reserved **`charges`** in 3B.3 (`ABILITIES.md` A1), never built.
- **Traits** (`CLASSES_AND_PROGRESSION.md` CP7) bring profile modifiers (kind 1) and always-on condition-style modifiers (kind 2) into the build. Items reuse both.

---

## Decisions

### IT1. Three equipment slots ✅ (Q14)

**Weapon**, **armour**, **trinket**. One item each. Equipment is changed only outside battle (on the world map, anywhere), never mid-fight.

### IT2. What an item is ✅

An item is an entry in a new catalog, `server/src/RpgGame.Api/Items/items.json`, loaded and validated at startup by an `ItemCatalog` like the other catalogs.

| Field | Meaning |
|---|---|
| `id`, `name`, `description` | As usual |
| `slot` | `weapon` / `armour` / `trinket` / `consumable` |
| `category` | Weapons: `light` / `heavy` / `shield` / `ranged` / `focus`. Armour: `light` / `medium` / `heavy` (`CLASSES_AND_PROGRESSION.md` CP9) |
| `rarity` | `common` / `uncommon` / `rare`: guides price and power budget (IT13) |
| `price` | Buying price in coin (IT11) |
| `weapon` | Weapons only: `melee` and/or `ranged` attack, each with its die, and the ranged attack's `range` (IT4) |
| `modifiers` | Profile changes at build time, the same vocabulary as trait kind 1 (`dodge`, `move`, `visionRange`, `perception`, `conditionResist`, `hp`, …) |
| `always` | Always-on condition-style modifiers, trait kind 2 (e.g. −50% flame damage taken, +1 accuracy with `spell` attacks) |
| `abilities` | Ability ids the item grants while equipped (item powers, IT7) |
| `charges`, `recharge` | Consumables and item powers: uses, and whether they refill at rest (IT6) |
| `stack` | Consumables: how many fit in one quick-use slot (IT5) |

**An equipped item is a trait you wear:** its `modifiers` and `always` go through exactly the same code paths as traits. The build (`CharacterBuild`, CP10 step 6) applies weapon, armour and trinket in that order. Item definitions, and the abilities they grant, are **snapshotted** onto the combatant like everything else, so retuning `items.json` never changes a running fight.

### IT3. Off-proficiency equipment can be worn, with a penalty ✅

Any character can equip any weapon or armour, but one outside its class's proficiencies (`CLASSES_AND_PROGRESSION.md` class table) comes with a penalty:
- **Weapon** (including `shield`): **−2 accuracy** with that weapon's attacks (melee and / or ranged, whichever it gives), so with the basic attacks, opportunity attacks and `"weapon"` abilities. A shield's Dodge bonus still applies.
- **Armour:** **−2 Dodge** on top of the armour's own effects.

The penalties are profile modifiers added by `CharacterBuild` at the equipment step (CP10 step 6), so the engine knows nothing about proficiency. The equip screen marks off-proficiency items in amber, with the penalty spelled out ("Not proficient: −2 accuracy"), and the tracker's tooltip names it. Trinkets and consumables have no categories: anyone can use them.

*Changed from the draft (can't equip), 2026-12-22: lets a character grab whatever the world offers, at a visible cost.*

### IT4. Weapons decide damage and how you attack ✅ (Q14)

A weapon gives a **melee attack** (die), a **ranged attack** (die + range), or both (thrown weapons). This replaces the single `BaseDamage` die for characters:
- The basic melee attack, opportunity attacks and melee `"weapon"` abilities use the **melee die**.
- The basic ranged attack and ranged `"weapon"` abilities use the **ranged die**, and the basic ranged attack can't reach past the weapon's **range**.
- A weapon without a ranged attack means **no basic ranged attack** (ranged *abilities* keep their own range and damage spec).
- A weapon without a melee attack (bows, wands) still allows an improvised melee strike at **d3**. **Unarmed** (no weapon) is d3 melee and no ranged attack.

**Engine change (E1):** `CombatProfile` gets `MeleeDamage` and `RangedDamage` (dice; null = that attack isn't available) and `RangedRange` (null = unlimited). `DamageSpec.Weapon` picks the die by the attack's roll kind. **Monsters don't change:** their profile's `damage` fills both dice and the range stays unlimited unless a profile sets `rangedDamage` / `rangedRange`. Old snapshots read the same way. The client's planning (the "click a far token = ranged attack" rule, greyed targets) and `PlanValidator` learn the range. The AI's shooter logic already handles ranged *abilities* with a range; basic ranged attacks get the same treatment.

### IT5. Party stash, worn equipment, quick-use slots ✅ (Q17)

- **Stash:** everything not worn or carried belongs to the **party** in one shared, unlimited stash (the party itself is defined in `WORLD_MAP.md`; it's the user's solo party, Q9).
- **Rations** (added with `WORLD_MAP.md` WM8): a stash-only supply item, not a consumable ability. Resting outside a town or unused safe camp spends one. 15 coin; at most 5 carried; a new campaign starts with 3.
- **Worn:** each character's three equipment slots.
- **Quick-use slots:** each character carries **3 quick-use slots** into battle. Each holds one consumable item, stacked up to the item's `stack` (usually 3). Only consumables in quick-use slots can be used in battle.

### IT6. Consumables are charged abilities ✅ (Q15)

A consumable is an item that grants one ability. Each use spends one item from the stack. Its ability is an ordinary ability with targeting, effects, AP cost and usually a cooldown of 1 (so nobody drinks three potions in one round). Charges spent in battle stay spent (Q15) and are written back with the battle's result, exactly once (roadmap H2.1 "results saved once").

Two kinds of charge:
- **Consumable** (potions, bombs): the item is gone when used. Restocked only from loot or shops.
- **Rechargeable** (`"recharge": "rest"`, item powers on equipment, IT7): charges refill when the party rests.

Cooldowns reset after every battle (Q12); charges don't.

**Engine change (E2):** the `charges` the ability schema reserved. `CombatantState` gains charges left per ability. `PlanValidator` refuses an ability with none left ("No charges left."). A charge is spent when the ability's tick is reached, the same moment its cooldown starts, whether or not it hits. The `RoundOutcome` reports charges spent, so the Api can write them back. The client shows "×2" on the ability button.

### IT7. Item powers ✅

Equipment can grant abilities (a Ring of Embers grants *Ember Flick*). An item power is an ability on the item. It has a cooldown, and optionally charges that recharge at rest. It shows in the ability bar like a class ability, marked with the item's name. Rare items are where powers live (IT13).

### IT8. Where loot comes from ✅ (Q16)

| Source | When | How it's defined |
|---|---|---|
| **Victory rewards** | Battle won | The encounter definition lists fixed items + coin, plus optional rolls (`"roll": [{ "item": "healing_potion", "chance": 50 }]`), rolled with the encounter's dice so seeded runs repeat |
| **Chests** | Reaching a chest node | Fixed contents in the world map file (`WORLD_MAP.md`) |
| **Enemy drops** | An enemy carrying items falls | `"carries": [...]` on a monster in the encounter definition. In H2.3 (before battlefield items) its items join the victory reward. From H2.3b they drop on its cell (IT9) |
| **Battlefield pickups** | Mid-battle, H2.3b | `"items": [{ "at": [x, y], "item": "…" }]` on the encounter definition (or the map file) |
| **Events, shops** | `WORLD_MAP.md` | |

Loot goes into the stash (consumables too), except what a character picks up mid-battle (IT9). Encounters are hand-tuned (Q22), and so is loot: no random item generation, no random stats. Rolls only decide *whether* a listed item appears.

### IT9. Items on the battlefield (H2.3b) ✅ (Q16)

- **What's there:** items lie on cells, from the encounter definition or dropped by a falling enemy that carries them. Several can share a cell. They don't block movement or sight.
- **Who sees them:** an item is seen when its cell is seen (`Vision`, per viewer as in 3C). The GM sees all. Dropped items appear when the fall is seen.
- **Pick Up:** a new action, `"pick_up"`, **1 AP**, resolved in the Effects phase on the cell the character is standing on when its tick is reached. It takes every item there. If two characters pick up from the same cell in the same tick, the first in plan order gets everything (the usual plan-order tiebreak).
- **Where it goes:** a consumable fills a free quick-use slot or tops up a stack, and **can be used in the same battle**. Anything else goes into the battle's **haul**.
- **Keeping it:** on a victory the haul goes to the stash, and on a **retreat** too (`ENEMY_AI.md` EA14, `WORLD_MAP.md` WM7). On a party wipe it's lost. Items left on the ground are lost either way.
- **Enemies don't pick items up** in H2.3b. That can come later as an AI consideration (`ENEMY_AI.md`).
- This is the first interactive battlefield object, so doors and levers (Later) reuse its shape: an object on a cell, seen per viewer, with an action that changes it.

**Engine change (E3):** `EncounterState.Items` (cell → items), the `PickUp` action type, drops added when a carrier falls (`ResolveFalls`), items in `RoundSightings`-based payload filtering, and a Redis key `encounter:{id}:items`.

### IT10. Starting equipment ✅

Each class starts with a **kit** (weapon + armour, plus 2 Healing Potions). When items land in H2.3, each class's `base` values are re-split so that **base + kit = the level-1 values in `CLASSES_AND_PROGRESSION.md`** (the CP6 anchor: today's presets). For example, the Vanguard's base Dodge drops by the +1 its starting shield gives. A level-1 character with its kit plays exactly as in H2.1.

### IT11. Currency: coin ✅ (Q18)

One currency, **coin**, held by the party.
- **Earned:** victory rewards (standard battle ~40, hard ~60, boss ~150), chests, events, selling.
- **Spent:** shops (including rations, below), and respec at a town (`CLASSES_AND_PROGRESSION.md` CP13).
- **Lost:** 25% of the party's coin on a party wipe (`WORLD_MAP.md` WM7).
- **Selling:** at half the buying price, at any shop.
- **Starting coin:** 100.
- **Respec price:** 25 × the character's level.

### IT12. Shops ✅

A shop node (`WORLD_MAP.md`) lists what it sells, each with unlimited stock unless the world map file says otherwise. It buys anything. Prices are the catalog's, with no haggling or reputation for now.

### IT13. Power budget by rarity ✅

A guide for writing items, not a rule the code checks:

| Rarity | Price | Budget |
|---|---|---|
| Common | 50–150 | One small profile modifier (+1 Dodge, +1 move, +2 vision), or a weapon's plain die |
| Uncommon | 200–400 | Two modifiers, or one always-on modifier (−1 damage taken from ranged, +1 accuracy with spells) |
| Rare | 500–900 | An item power (IT7), or an always-on modifier plus a profile modifier |
| Consumables | 20–60 | One ability use |

No accuracy above +1 on any item: hit chance is d20 + accuracy ≥ Dodge, so +1 is already 5 percentage points (`CLASSES_AND_PROGRESSION.md` CP6).

### IT14. Quick Battle ✅

Preset combatants built from a class can list `"equipment": ["longbow", "brigandine", "lens_of_far_seeing"]` and `"items": ["healing_potion", "healing_potion"]` (quick-use slots). Without them a class gets its kit. Monsters can `"carry"` items (drops, H2.3b). Battlefield items can be placed with the preset's `"items"` list.

### IT15. How items reach the enemy AI ✅

Item powers and consumables are abilities, so the H2.2 scoring AI can use them with no item-specific code. One new consideration: **a charge is a scarce cost.** A monster's potion is scored lower when it isn't needed (not below half HP), so it isn't wasted. Picking items up is a later consideration (IT9). Always-on item modifiers reach the AI through `ConditionMath` like traits.

---

## Starter items (draft content)

Enough to equip all six classes, with a few upgrades and consumables. ⏳ means a new effect kind or hook is needed.

### Weapons

| Item | Category | Attack | Notes | Rarity |
|---|---|---|---|---|
| Dagger | light | melee d4 · ranged d4, range 5 | Thrown | common |
| Short Sword | light | melee d6 | | common |
| Sword & Shield | shield | melee d6 | +1 Dodge | common |
| Longsword | heavy | melee d8 | | common |
| Greataxe | heavy | melee d10 | −1 Dodge | common |
| Javelins | ranged | melee d6 · ranged d6, range 6 | Thrown | common |
| Shortbow | ranged | ranged d6, range 10 | | common |
| Longbow | ranged | ranged d8, range 14 | | uncommon |
| Crossbow | ranged | ranged d8, range 10 | +1 ranged accuracy | uncommon |
| Staff | focus | melee d4 | +1 accuracy with `spell` attacks (always) | common |
| Wand of Sparks | focus | ranged d4, range 8 | Power: *Spark Chain* (2 targets, d4), 2 charges, recharge at rest | rare |
| Ember Blade | light | melee d6 | Hits deal +1 `flame` damage (always) ⏳ (needs a damage-tag-added modifier) | rare |

### Armour

| Item | Category | Effect | Rarity |
|---|---|---|---|
| Padded Jacket | light | +1 Dodge | common |
| Brigandine | medium | +1 Dodge, −1 damage taken | uncommon |
| Chain Coat | medium | −1 damage taken | common |
| Plate | heavy | −2 damage taken, −1 Dodge, −1 move | uncommon |
| Warding Robes | light | −50% `flame` damage taken (always) | rare |

### Trinkets

| Item | Effect | Rarity |
|---|---|---|
| Lens of Far Seeing | +2 vision | common |
| Hunter's Charm | +2 perception | common |
| Boots of Striding | +1 move | uncommon |
| Amulet of Resolve | +25 condition resist | uncommon |
| Ring of Embers | Power: *Ember Flick* (ranged d6 + Burning, range 6, cooldown 3) | rare |
| Ley Compass | +1 Channeling power ⏳ (the Ley-Touched hook, CP7) | rare |

### Consumables (stack 3)

| Item | Ability | AP | Price |
|---|---|---|---|
| Healing Potion | Heal self or an adjacent ally d8+2 (can't revive a Downed ally) | 2 | 25 |
| Firebomb | Thrown range 5: d6 `flame` + Burning | 2 | 40 |
| Flash Powder | Dazzled on an enemy within 3 | 1 | 30 |
| Draught of Haste | Hasted (self) | 1 | 50 |
| Stoneskin Tonic | Fortified (self) | 1 | 40 |
| Smoke Bomb | Hide (self), even when seen ⏳ (hook) | 1 | 50 |
| Revival Draught (rare, stack 1) | Bring a Downed or Stable adjacent ally back up with d4 HP (an ordinary heal effect with `canRevive`) | 2 | 150 |
| Antidote | Remove Poisoned ⏳ (needs `remove_condition`, like Cleanse) | 1 | 20 |

### Class kits

| Class | Weapon | Armour |
|---|---|---|
| Vanguard | Sword & Shield | Chain Coat |
| Reaver | Greataxe | Padded Jacket |
| Ranger | Shortbow | Padded Jacket |
| Rogue | Dagger | Padded Jacket |
| Mystic | Staff | Padded Jacket |
| Arcanist | Staff | — |

---

## Data (high level)

- **Catalog:** `Items/items.json` (+ abilities granted by items in `abilities.json`, tagged `item`).
- **Postgres:** `Party` (owner, coin; extended by `WORLD_MAP.md`), `PartyStashItem` (party, item id, quantity, charges for rechargeables), `CharacterEquipment` (character, slot, item id, charges left), `CharacterQuickSlot` (character, index, item id, quantity).
- **Snapshot:** equipped items' definitions and granted abilities go into `EncounterCombatant.Profile`; quick-use slots become charged abilities on it.
- **Redis:** per-encounter charges left (with cooldowns), battlefield items and the haul (H2.3b).
- **Result write-back** (once): charges and quick-use stacks spent, haul to stash, loot and coin.

## Slicing (for the H2.3 / H2.3b sprint docs)

- **H2.3 PR 1, weapons in the engine:** E1 (melee / ranged dice, ranged range), the weapon in `CharacterBuild`, Quick Battle `equipment`. Monsters unchanged.
- **H2.3 PR 2, catalog and equipment:** `ItemCatalog`, armour and trinkets through the trait code paths, kits, re-split class bases (IT10), proficiency checks.
- **H2.3 PR 3, charges and consumables:** E2, quick-use slots, the ability bar's ×n.
- **H2.3 PR 4, party inventory:** `Party`, stash, equip / unequip screen, coin, victory loot, write-back.
- **H2.3b:** E3, battlefield items, Pick Up, drops, fog.
- Shops, chests and respec pricing land with the world map (H2.4).

---

## Changes to other docs when this locks

- `ABILITIES.md`: `charges` built (A1); item-granted abilities.
- `CLASSES_AND_PROGRESSION.md`: CP9 off-proficiency settled (wearable with −2 accuracy / −2 Dodge, IT3); CP10 step 6 adds those penalties; base values re-split with kits (IT10); respec price 25 × level (IT11).
- `ROADMAP_STRATEGIC.md`: H2.3 / H2.3b PR plans; mark this doc locked.
- Horizon 1 tuning default "ranged attacks unlimited" changes for characters (IT4).

---

## Resolved questions (2026-12-22)

1. **Off-proficiency:** can be equipped with a penalty: −2 accuracy for a weapon, −2 Dodge for armour (IT3; draft had "can't equip").
2. **Ranged range:** characters' basic ranged attacks use their weapon's range (IT4). Monsters stay unlimited unless their profile sets one.
3. **No ranged weapon:** no basic ranged attack; thrown weapons (daggers, javelins) give one (IT4).
4. **Quick-use slots:** 3 slots of up to 3 each (IT5).
5. **Pick Up:** 1 AP, on your own cell, takes everything; a picked-up consumable can be used in the same battle (IT9).
6. **Haul on a wipe:** lost (IT9).
7. **Potions and Downed allies:** ordinary potions can't revive; a rare, expensive Revival Draught can (starter items).
8. **Coin:** as drafted, tuned in play (IT11).
