# Stamina, Mana & Defence — Design Spike

> **Status:** 📝 Draft 2026-12-25. The direction was agreed the same day ([Agreed](#agreed-2026-12-25)), but the doc isn't locked until the prototype has been played. SM13's names, SM15, SM17 and SM18 were written after that and are still proposals, apart from the answers noted under Agreed. SM2, SM3, SM5 and SM6 were changed after a quick simulation (`docs/roadmap/SPRINT_STAMINA_PROTOTYPE.md`). All numbers are untested starting points.
>
> **Reopens:** `CLASSES_AND_PROGRESSION.md` (CP1, CP3, CP7, CP8 and all the class tables), `ROADMAP_STRATEGIC.md` Q1 and Q3, parts of `ITEMS.md`, `LEY_LINES.md`, `ENEMY_AI.md` and `SPRINT_H2_2.md` ([impact table](#what-this-changes-in-other-docs)). Those docs stay as they are until this one locks.

---

## Goal

**Given:**
- Every combatant has **stamina** and **mana**.
- Attacking, blocking, dodging and being hit by most physical weapons cost stamina. It comes back quickly for a character who holds actions back or does something other than move or attack.
- Most spells cost mana. Ley energy affects what they cost. Consumables restore both.
- **Poise**, as in souls-like games: heavy armour and physical attributes give more of it. Some moves (Shield Bash, Kick) hurt stamina more than health.
- Dodging and blocking have different consequences, and defence is only as good as the stamina or mana left to pay for it.
- Six classes with two subclasses each.
- Core stats return, designed in their own spike.
- The mind / body / resonance sources of magic are retired.

**The decision this should create each round:** press the attack now, or keep enough back to defend yourself?

---

## Proposals: resources

### SM1. Each limit has one job

Today AP and cooldowns limit actions. Adding stamina and mana makes four limits, which is too many unless each does something different.

| Limit | Job | Resets |
|---|---|---|
| **AP** | How much fits in one round, and in how many ticks | Every round |
| **Stamina** | How long you can keep up physical effort and defence | Within a round or two |
| **Mana** | How much magic you have for the whole fight | Slowly |
| **Cooldowns** | Only for abilities that would be a problem twice in a row (Stuns, Miracle, Firestorm) | As today |

All 61 abilities have a cooldown today. **Proposed:** remove it from most of them and let the cost do the limiting.

### SM2. Stamina comes back from AP not spent on moving or attacking

**Proposed:** at the end of the round, regain 2, plus 2 for each AP not spent on moving or attacking. Unspent AP counts, and so does AP spent on spells, items, Stabilize or Call Out.

- This needs no Rest action, and it makes leaving AP unspent a real choice.
- Moving has no stamina cost of its own; it costs you the recovery. Dash and Charge do cost stamina.

Example, with a pool of 12, 4 AP, attacks costing 3 stamina, and two incoming attacks costing 2 each:

| Round | Spent | Regained | Net |
|---|---|---|---|
| Two attacks | 6 + 4 | 2 | **−8** (Winded in the second round) |
| One attack, 2 AP held | 3 + 4 | 2 + 4 | **−1** (can go on for a long time) |
| Rest | 0 + 4 | 2 + 8 | **+6** |

### SM3. Any stamina left is enough to act

A queue is planned before anyone knows what will hit them, so stamina can run out halfway through it.

**Proposed:** the souls rule. With 1 or more stamina you may attack or defend, and the full cost is charged, so stamina can go below 0 and has to be earned back. (The first draft stopped the cost at 0. In the simulation that made a tired fighter's extra attacks nearly free, and attacking flat out was always best.) Planning **warns** about a queue that looks too expensive but doesn't reject it. Mana is strict: planning rejects spells you can't pay for, and mana for queued spells is reserved, so a magic barrier can't use it up.

### SM4. Costs settle with the tick

**Proposed:** everything in a tick reads stamina and mana as they were when the tick started, and the changes are netted at its end, as HP is. Otherwise the order of two simultaneous attacks would decide who was too tired to block.

---

## Proposals: defence

### SM5. Poise is a stat, stamina is the meter

**Proposed:** no third bar. Each physical attack has an **impact** (stamina damage). **Poise** is subtracted from it. Heavy armour raises poise; so will a physical stat.

At **0 stamina** a combatant is **Winded**: it can't attack or defend, and hits on it do extra damage (+4 to start with). If a *hit* took it to 0 it's also **Staggered**: it loses its next queued action. It can't be Staggered again until the end of the next round. (The first draft also returned it to half its pool, which rewarded running out.)

### SM6. One roll, three results

The hit check stays one d20 + accuracy against a defence number. What changes is what happens below that number:

| Roll total | Result | Cost to the defender |
|---|---|---|
| Below 8 (base) | Misses by itself | Nothing |
| 8 up to the defence value | **Defended**: dodged, blocked or stopped by a barrier | Per SM7 |
| Defence value or more | **Clean hit**: HP damage less armour | Impact less poise |

Defence values need to be about 11 to 15. Today's Dodge of 9 to 13 leaves almost no middle band: a Vanguard at 10 would block two faces of the d20.

A defender who can't defend (Winded, Stunned, unaware of a Hidden attacker) is hit on 8 or more. That makes tired and unaware targets dangerous in the same way, with no extra rule.

### SM7. Dodge, block and barrier

| | **Dodge** | **Block** | **Barrier** |
|---|---|---|---|
| When it works | No damage, no added effects | Damage reduced by the block value; added effects land only if damage gets through | As block, for spells and weapons |
| Cost | Flat, whatever the blow | Impact less poise, at least 1 | Mana |
| Good against | One big blow, Shield Bash, Kick, poisoned blades | Many light attacks | Whatever you have mana for |
| Weak against | Many attackers | High-impact moves | Long fights |
| Lost when | Rooted; heavy armour makes it dearer | No shield or melee weapon in hand; arrows need a shield | Out of mana |

**Proposed:** defence is automatic. Gear and class set which kind a character uses, so nothing is added to planning. A dodge doesn't move the character: a real step would disturb paths, contested cells and opportunity attacks.

Each class then has its own answer to being hit: Vanguard blocks, Scout dodges, Ravager takes it on poise, Mystic and Arcanist use a barrier.

### SM8. The Defend action goes

**Proposed:** remove it. AP held back already becomes stamina, which becomes defence. The replacement for an unplanned or timed-out combatant is an empty queue. This also removes Guarded.

The existing reactions stay and cost stamina: opportunity attacks, Brace, Overwatch, Parry (a successful one also costs the *attacker* stamina) and Intercept (the interceptor pays to block).

### SM9. Damage has a type, and armour is a number

"Ignores armour" needs armour to exist. **Proposed:** `physical` and `magic` damage. Armour is a flat reduction to physical damage. Poise resists physical disruption; today's condition resist becomes resistance to magical disruption. Physical stuns (Shield Bash, Garrote) become impact, and Stunned is kept for magic.

HP is 12 to 24 and weapons roll d4 to d10, so armour above 2 would make light weapons useless.

---

## Proposals: magic

### SM10. Mana

- **Proposed:** full at the start of each battle, with a small amount regained each round (Mystic more; Arcanist has the larger pool).
- Every caster has one free basic spell through a focus, so an empty pool isn't an empty turn.
- "Spell" needs a clear definition. Only 8 abilities carry the `spell` tag; Mend, Haste, Hex and Entangle don't.

### SM11. Ley energy and mana

**Proposed:** Channeling cuts the mana cost of spells by the cell's power (at least 1 left), with the existing +1 for a matching aspect. The Adept affinity, which shortens cooldowns, becomes mana regained per power, since most cooldowns go.

Naturalist (elemental) and Healer (holy) want affinities tied to an *aspect*. `LEY_LINES.md` made every affinity work on every ley point on purpose, so this is a real change: an affinity gains an optional aspect filter.

### SM12. Mind / body / resonance retired

A small change. They exist only as the "Internal Magic Sources" section of `MAGIC_SYSTEM.md` (pact, body, cognitive, resonance), plus mentions in `GAME_DESIGN.md` and the roadmap. Nothing was built. Class now answers the question: divine for Mystic, arcane for Arcanist.

---

## Proposals: classes

### SM13. Six classes, twelve subclasses

The structure is agreed: six classes, two subclasses each. Names and details are working suggestions.

| Class | Identity | Defence | Subclasses | Grows from |
|---|---|---|---|---|
| **Vanguard** | Blocks, high poise | Block | **Champion**: ally buffs, special melee attacks · **Breaker**: poise damage, moves that add conditions | Vanguard |
| **Ravager** | Melee attack and damage | Poise | **Reaver**: more damage, ignores armour · **Dreadcaller**: intimidation, debuffs | Reaver |
| **Scout** | Dodges | Dodge | **Acrobat**: mobility, moving through enemies · **Assassin**: extra damage to unaware or occupied enemies | Rogue |
| **Ranger** | Precise, balanced | Dodge (lighter) | **Archer**: ranged damage and accuracy · **Tracker**: reads enemies' behaviour (SM17) | Ranger |
| **Mystic** | Divine spells, fast mana recovery | Barrier | **Naturalist**: nature spells, elemental ley · **Healer**: healing and buffs, holy ley | Mystic |
| **Arcanist** | Arcane spells, large mana pool | Barrier | **Discerner**: reads enemy magic (SM17) · **Luminary**: more spells, empowers them | Arcanist |

**Name clashes:** `ravager` is already a ley affinity, `reaver` is a class id on saved characters, and `scout` is a combat profile. **Proposed:** keep the class names, rename the affinity, and migrate characters (reaver → ravager, rogue → scout).

### SM14. When a subclass is chosen

**Proposed:** at level 3, early enough to shape most of a ten-level run and late enough to know the class. The subclass gives fixed features at 3, 7 and 10. The choices at 2, 4, 6 and 8 stay with the base class. That's 36 subclass features instead of twelve full tables.

### SM15. Subclasses that need new rules

| Subclass | What's missing today | Size |
|---|---|---|
| **Tracker** | Enemy behaviours and fleeing, which arrive with the enemy AI (H2.2 PR 3b) | Small after H2.2 |
| **Discerner** | Hidden enemy information (SM17) | Small after SM17 |
| **Acrobat** | Moving through enemies: pathfinder on server and client, and contested cells | Medium |
| **Assassin** | A definition of "occupied". Proposed: an enemy with another of your allies next to it | Small |
| **Luminary** | Empowering a spell at planning (more mana, more effect) | Small to medium |
| **Dreadcaller** | Nothing if fear is a condition; forced fleeing would be new | Small |
| Champion, Breaker, Reaver, Archer, Healer, Naturalist | Covered by impact, armour, conditions and SM11 | Small |

The animal companion is dropped: it was the only subclass needing a second combatant per character.

### SM17. What you know about the enemy

**Agreed:** the details of spells and special abilities aren't shown to the other side. Today every enemy a player sees comes with all its abilities, cooldowns and conditions.

**Proposed split:**

| Information | Who knows |
|---|---|
| HP, stamina, conditions, visible gear | Anyone who sees the enemy |
| Abilities and spells | Hidden until learned |
| Mana, cooldowns, what an active spell effect does and how long it lasts | Discerner |
| Behaviour type, how close it is to fleeing, who it is likely to go for | Tracker |

**Ways to learn an ability (proposed, cheapest first):**
1. **See it used.** Its name and what it did stay known for the rest of the battle.
2. **Study**, an action that reveals one unknown ability of an enemy in sight.
3. **Subclass:** Discerner reveals spells on sight; Tracker reveals behaviour.
4. **Later:** a bestiary kept between battles, scouting and events on the world map.

The rule works both ways: the enemy AI shouldn't plan around party abilities it hasn't seen. The GM still sees everything. The server must leave unknown details out of what it sends, as fog of war does; hiding them on screen isn't enough.

Discerner and Tracker mustn't be required to play well. Everyone gets 1 and 2; the subclasses get it sooner and for free.

### SM18. Every class has a way out

**Agreed in principle:** being caught by several enemies once shouldn't end the game, so each class can get out of trouble in its own way.

**Proposed rules:**
- Every class has its escape from **level 1**.
- It **costs no stamina** and works while Winded. An escape paid for with stamina would fail exactly when it's needed.
- It costs AP and has a **cooldown** of about 3 rounds. This is one of the few places a cooldown stays (SM1), so being caught twice in a row is still dangerous.
- It provokes no opportunity attacks. Used first in the queue, it gets clear before melee attacks land that tick, since movement resolves first.
- Rooted stops the ones that are movement on foot. Blink still works.

| Class | Escape (draft) | New rules |
|---|---|---|
| **Vanguard** | *Hold Fast*: stays put; regains some stamina and can't be Staggered this round | Small |
| **Ravager** | *Break Out*: knocks an adjacent enemy back one cell, then moves | Forced movement |
| **Scout** | *Tumble*: moves through one enemy's cell | Passing through enemies |
| **Ranger** | *Leap Back*: jumps up to 3 cells away, over bodies, rough ground and slopes | Jump movement |
| **Mystic** | *Repel*: pushes all adjacent enemies back one cell | Forced movement |
| **Arcanist** | *Blink*: teleports up to 4 cells to a cell in sight | Teleport |

**Agreed:** the Mystic's and Arcanist's escapes cost no mana either, so an empty pool doesn't trap them. The cooldown limits them.

Disengage stays as the basic option for everyone, but only helps when there's a free cell to step to. The prototype can start with *Hold Fast*, plus an Escape-like Disengage (free of stamina, longer reach) standing in for the other five.

---

## Proposals: core stats (scope for the next spike)

### SM16. Stats feed the profile

This reverses Q1 and CP1. It's cheap to leave open, because the rules engine reads only the final combat profile and `CharacterBuild` is the one place that makes it.

- **This spike** decides which values the profile holds: max stamina, max mana, recovery of each, defence kind and value, block value, armour, poise, impact.
- **The stats spike** decides how class + stats + items produce them, and whether stats come from class, level or player choice.

`GAME_DESIGN.md` has a useful test for each stat: it should feed several values and force a trade-off.

---

## Main risks

1. **Being outnumbered gets worse.** Every attacker drains the target, and a drained target is easier to hit. Three against one could become unwinnable. The brakes are SM4, the stagger limit in SM5, and an escape for every class (SM18). Playtesting has to show whether they're enough.
2. **Slower fights.** If holding back is always right, both sides wait. The steady state should favour a little aggression.
3. **Too much to read.** Three bars per token, plus AP and conditions. This needs a Scene Lab pass before the UI is built.
4. **A lot of content on untested rules.** Hence the order below.

---

## What this changes in other docs

| Doc | Change |
|---|---|
| `CLASSES_AND_PROGRESSION.md` | CP1 reversed; CP3 gains subclasses; CP7 traits that touch Dodge or cooldowns; CP8 affinities; CP11 migration; every class table |
| `ABILITIES.md` | Stamina and mana costs, impact, damage type; most cooldowns go |
| `ITEMS.md` | Weapons get impact; armour gets armour, poise and dodge cost; shields get a block value; stamina and mana potions; class kits; item budgets |
| `LEY_LINES.md` | Mana cost, Adept, aspect-tied affinities, one affinity renamed |
| `ENEMY_AI.md`, `SPRINT_H2_2.md` | The architecture holds. The AI knows only the party abilities it has seen (SM17). Also new: the value of stamina damage and of holding AP back. The goal of matching today's plans no longer fits, because today's rules change |
| `WORLD_MAP.md` | What a rest restores; events that name [Rogue]; Tend Wounds |
| `DEFEAT_AND_INCAPACITATION.md` | Stamina and mana after being revived |
| `TICK_RESOLUTION.md`, `DESIGN_SPIKE.md` | Netting covers three pools; Defend goes |
| `MAGIC_SYSTEM.md`, `GAME_DESIGN.md` | Internal magic sources removed; Resource Management and stats sections |

**In code**, beyond the rules engine: monster profiles and 23 Quick Battle presets need the new values; 44 of 237 rules scenarios use Defend; battle reports need new counters; feed text, playback cards, the shared plan-validation cases and the E2E numbers change.

---

## Suggested order

1. Settle this doc.
2. **Prototype** stamina, poise and defence in the rules engine with **today's six classes** and rough numbers and simple escapes (SM18), played in Quick Battle, including a three-against-one fight. Go on only if it's fun.
3. Core stats spike.
4. Mana and ley changes.
5. Rewrite `CLASSES_AND_PROGRESSION.md`, then build the six base classes, then subclasses.
6. Enemy AI (H2.2), then Tracker, items, world map and level-up.

During steps 2 to 5 the current AI needs one small rule: hold AP back when stamina is low. **Escape** (H2.2 PR 3a) doesn't depend on any of this and can be built at any time.

---

## Agreed (2026-12-25)

1. Poise is a stat that reduces stamina damage, not its own meter (SM5).
2. Any stamina left is enough to act (SM3).
3. Dodge and block differ as in SM7, and are automatic from gear and class.
4. Most cooldowns go (SM1).
5. Mana refills between battles at first (SM10).
6. Details of enemy spells and special abilities are hidden from the other side (SM17).
7. Subclass at level 3 (SM14).
8. No animal companion; a Ranger subclass that reads enemies instead (SM13).
9. Each class has its own escape (SM18).
10. This comes before the enemy AI and the rest of H2.
11. Seeing an ability used is enough to know it for the rest of the battle (SM17).
12. Casters' escapes cost no mana (SM18).
13. Some monsters, such as skeletons and golems, can be exempt from stamina. Not needed for the prototype.
14. The rules changed after the simulation: stamina debt, +4 damage against Winded, no return to half stamina (SM3, SM5).

## Open questions

1. Is Study worth an action (SM17)?
