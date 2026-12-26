# Sprint — Stamina Prototype

> **Purpose:** Implementation guide for the prototype of stamina, poise, dodging and blocking. Hand this to Claude Code alongside `CLAUDE.md`. The design is `docs/design/STAMINA_AND_MANA.md` (SM1–SM18); this doc picks the part to build first and settles its details.
>
> **Status:** ✅ Confirmed 2026-12-25, including the four rule questions ([Resolved questions](#resolved-questions-2026-12-25)). Numbers are starting points, tuned without reopening the doc. Note any change made during implementation here.
>
> **Goal:** Find out whether stamina makes battles more interesting **before** classes, stats, items and the AI are rebuilt on it. It runs on today's six classes, behind a switch, so today's rules stay exactly as they are and any Quick Battle can be played both ways.

---

## Requirements

| # | Requirement | Where | PR |
|---|---|---|---|
| G1 | A stamina rules mode in the engine, off by default; with it off, every existing test passes unchanged | T1 | 1 |
| G2 | Stamina: costs, debt, recovery, Winded, Staggered | T2–T5 | 1 |
| G3 | Dodge, block, poise, armour and impact | T6–T8 | 1 |
| G4 | A balance test on the real engine: does pacing yourself pay? | T9 | 1 |
| G5 | A **Stamina rules** checkbox for any Quick Battle | P1–P3 | 2 |
| G6 | Stamina on screen: bars, planning forecast, feed, playback | P4–P6 | 2 |
| G7 | The enemy AI paces itself | P7 | 2 |
| G8 | Two simple escapes, and an **Outnumbered** Quick Battle | E1–E3 | 3 |
| G9 | A playtest, and a decision to go on, retune or stop | [Playtest](#playtest-and-decision) | after 3 |

**Not in scope:** mana, barriers and ley changes; core stats; new classes and subclasses; removing cooldowns (kept as they are, so only one thing changes at a time); hidden enemy abilities (SM17); the other four escapes; stamina potions; monsters that never tire; stamina in GM-run or persistent battles.

---

## What a quick model showed

Before writing this I ran a small simulation: one hero in melee with one to three Grunts, 4 AP, attacks only. There was no movement, no abilities and no reactions, so treat it as a guide to which rules work, not as balance numbers.

**1. The first draft's rules didn't create a choice.** Attacking flat out did as well as or better than pacing yourself in nearly every matchup. Two causes:
- Costs stopped at 0, so a tired fighter's extra attacks were partly free.
- Returning to half stamina after hitting 0 rewarded burning out. It doubled an all-out Vanguard's wins against three Grunts (20% to 41%).

**2. Today's Dodge values are too low for this.** An attack is only *defended* from 8 up to the defence value, so a Vanguard at 10 would block just two faces of the d20. Defence values need to be about 11 to 15.

**3. This set works** (attack cost 3, recovery 2 + 2 per AP, debt, +4 damage against Winded). Hero's win rate over 2,500 fights each, about ±2 points:

| Matchup | Always attack twice | **Mix** | Always attack once | Today's rules |
|---|---|---|---|---|
| Vanguard v 2 Grunts | 69% | **89%** | 71% | 57% |
| Vanguard v 3 | 14% | **31%** | 13% | 5% |
| Reaver v 3 | 39% | **65%** | 20% | 9% |
| Rogue v 2 | 20% | **32%** | 24% | 21% |

*Mix* attacks twice above half stamina, once while it can afford it, and rests otherwise. Here the Grunts use it too.

**4. Being outnumbered didn't get worse than today** at these numbers, which was the main worry.

**5. Fights got longer:** about 7 to 9 rounds instead of 3 to 5. That's the main thing to watch. Lowering every defence value by 2 took off about a round.

---

## Decisions

### Engine (T) — PR 1

#### T1. A switch in `RulesConfig`

`RulesConfig.Stamina` (a `StaminaRules` record with the shared numbers below, or null = off, the default). The resolver, `PlanValidator`, `EnemyAi` and `BattleStats` already take a `RulesConfig`. All 237 scenarios and the pinned feed text stay as they are, and removing the prototype is one deletion.

| `StaminaRules` | Value |
|---|---|
| `AttackCost` | 3 |
| `Recovery` / `RecoveryPerAp` | 2 / 2 |
| `DebtLimit` | 6 |
| `BaseDefence` | 8 |
| `WindedDamage` | 4 |

#### T2. Per-combatant values

`CombatProfile.Stamina`: a `StaminaProfile` with `Max`, `Defence`, `Kind` (`Dodge` / `Block`), `DodgeCost`, `BlockValue`, `BlocksRanged`, `Poise`, `Armour`, `Impact`.

| | Max | Defence | Block value | Poise | Armour | Impact |
|---|---|---|---|---|---|---|
| Vanguard | 12 | Block 15, arrows too | 3 | 1 | 0 | 2 |
| Reaver | 12 | Block 11 | 2 | 2 | 1 | 3 |
| Rogue | 12 | Dodge 15 | | 0 | 0 | 2 |
| Ranger * | 10 | Dodge 14 | | 0 | 0 | 2 |
| Mystic * | 10 | Dodge 13 | | 0 | 0 | 2 |
| Arcanist * | 8 | Dodge 13 | | 0 | 0 | 2 |
| Grunt | 8 | Dodge 10 † | | 0 | 0 | 2 |
| Brute * | 14 | Block 9 † | 2 | 2 | 1 | 3 |

† Lowered by 2 after the first playtest ([below](#first-retune-2026-12-26)).

\* Not in the model: first guesses. The Bruiser, Skirmisher and Scout profiles copy Reaver, Ranger and Rogue. `DodgeCost` is 2 for everyone. The Mystic and Arcanist dodge for now, because barriers need mana. In this mode `Defence` replaces `Dodge`.

#### T3. What costs stamina

- **Basic attacks** and **opportunity attacks:** 3.
- **Weapon abilities:** 1.5 × their AP, rounded up (2 AP → 3, 3 AP → 5), charged once however many targets they hit.
- **Dash and other pure movement abilities:** 2.
- **Brace, Overwatch:** as weapon abilities, charged when they fire. **Parry, Intercept:** free to prepare; the defence they lead to is paid as usual.
- **Spells, heals, buffs, debuffs, Stabilize, Call Out, Hide, moving, Disengage:** nothing. Cooldowns still limit spells.

An ability may override this with an optional `"stamina": { "cost", "impact", "skipConditions" }` block, read only in this mode. Shield Bash and Garrote use it: impact 5, and they no longer Stun.

#### T4. Paying, debt and recovery

- With **1 or more** stamina a combatant can attack or defend. The full cost is taken, so stamina can go **below 0**, down to −6.
- Costs and impact are read from stamina at the start of the tick and netted at its end, with HP (SM4). The movement step of an opportunity attack nets its own batch, as HP does today.
- At the end of the round: +2, and +2 for each AP not spent on moving or attacking. Moves, Disengage, basic attacks, weapon abilities and movement abilities count as spent; everything else recovers, and so do actions lost to being Staggered or Winded.

#### T5. Winded and Staggered

- **Winded** (stamina 0 or less): can't attack, make opportunity attacks or defend, and hits on it do **+4 damage**. Other actions still work. It ends when stamina is above 0.
- **Staggered:** if a *hit or blocked blow* brings stamina to 0 or less, the combatant also loses its next queued action this round. Not again until the end of the next round.
- An attack a Winded or Staggered combatant can't make is reported like a blocked action, and an ability lost that way doesn't start its cooldown.
- A combatant healed back up from Downed returns with half its stamina.

#### T6. The attack roll

One d20 + accuracy, as today, with every existing bonus. Dodge bonuses and penalties (conditions, Channeling, traits, Parry) apply to `Defence`.

| Total | Result |
|---|---|
| Below 8 | Miss. Costs the defender nothing |
| 8 to below Defence | **Dodged** or **blocked** |
| Defence or more | **Clean hit** |

A combatant that can't defend (Winded, Stunned) has a defence of 8, so there's no middle band. Rooted stops dodging but not blocking. A block without `BlocksRanged` doesn't work against ranged attacks, and no block works against a `spell`. Finishing blows and attacks that can't miss work as today.

#### T7. What each result does

| | HP damage | Stamina lost | Added conditions |
|---|---|---|---|
| **Dodged** | None | 2 | None |
| **Blocked** | Damage − block value − armour, at least 0 | Impact − poise, at least 1 | Only if damage got through |
| **Clean hit** | Damage − armour, at least 1 | Impact − poise, at least 0 | Yes |

Spells ignore armour and have no impact. Conditions that change damage taken apply before armour. An attack counts as a hit for abilities' "on a hit" effects only on a clean hit or a block that did damage.

#### T8. No Defend

In this mode planning refuses `defend` ("Defend isn't used with stamina rules."). Wherever the server fills in a missing plan with Defend (timer, Force Resolve, lock-in), it uses an empty queue. Locking in with nothing planned is allowed: it's how you rest.

#### T9. Does pacing pay, on the real engine?

`StaminaBalanceTests` replays the four matchups above through `RoundResolver`, with the same three policies and seeded dice, and prints the table. It checks that *mix* beats both others by 5 points in at least three of the four. It should take a few seconds; if it takes longer, lower the number of fights.

If the real engine disagrees with the model, **stop and retune before PR 2**.

### Playing it (P) — PR 2

#### P1. Starting one

`StartQuickBattle(presetId, staminaRules)`, and a **Stamina rules (prototype)** checkbox next to the preset list, remembered in the browser. Play again and Restart keep it. A checkbox rather than separate presets, so the same battle can be compared both ways.

#### P2. Data

Optional `stamina` values in `profiles.json` and `classes.json`, validated at startup and snapshotted on `CombatProfileValues` (one migration, model snapshot only). No stamina growth per level, but a class's `dodge` gains, and dodge from kind-1 traits or preset overrides, add the same amount to `Defence` (Veterans is level 7).

#### P3. Live state

- `ActiveEncounter` gains `staminaRules`.
- A new Redis hash `encounter:{id}:stamina`: combatant id → `{ stamina, steadyRounds }` (rounds during which it can't be Staggered). Cleared with the encounter, and included in the rejoin snapshot.
- `SetupHash` includes the switch when it's on, so battle reports don't mix the two rule sets.

#### P4. On the wire

- **Planning rows:** `stamina`, `maxStamina`, `defence`, `defenceKind`, `poise`, `armour`. The phase carries the shared numbers, as `apCosts` does.
- **`AttackResult`:** `defended` (`dodged` / `blocked` / null), `staminaDamage`, `windedDamage`.
- **`TickResult`:** each combatant's stamina after the tick, and who became Winded or Staggered.
- **End of round:** stamina regained.
- Seen enemies' stamina is public (SM17). In fog the existing filters apply: no rows for enemies the viewer didn't see.

#### P5. Planning

- A thin stamina bar under each token's HP bar and in the tracker, with numbers in the tooltip.
- The action bar shows the forecast: "Stamina 12 → 6, then +2 at the end of the round", with a **warning** when the queue goes to 0 or less: "You'll be Winded: no defence, +4 damage taken". It never blocks the plan. The forecast leaves out what enemies might do, and says so.
- Defend is hidden. Lock In with an empty queue reads **Rest**.

#### P6. Playback and feed

- DODGED and BLOCKED replace MISS where they apply; WINDED and STAGGERED show like DOWN does. The stamina bar runs down exchange by exchange, as HP does.
- Feed: "Goblin's attack on Bram is blocked: 1 damage, −1 stamina", "Kestrel dodges Goblin's attack (−2 stamina)", "Goblin is Winded", "Goblin is Staggered and loses its next action", "Bram recovers 6 stamina".
- Reuse existing beats. A Scene Lab pass on the look waits until the rules are kept. Add one scene with every new event.

#### P7. The enemy AI

One step after today's rule chain, only in this mode: above half stamina, keep the whole queue; at or below half, keep one attack; if stamina is too low to pay for one attack, drop its attacks. Defend is removed. This is the model's *mix* policy. The real answer comes with the scoring AI.

### Escapes (E) — PR 3

#### E1. Hold Fast (Vanguard)

2 AP, cooldown 3, self, no stamina cost, works while Winded. Regain 4 stamina at the start of its tick and can't be Staggered this round. New effect kind: `restore_stamina`.

#### E2. Break Away (everyone else)

2 AP, cooldown 3, no stamina cost, works while Winded. A move of up to 4 cells that provokes nothing, outside the movement budget, resolved in the tick's movement, so before that tick's attacks land. Built from the existing `move` effect with `disengage`. It stands in for the five class escapes that need new movement rules (SM18). Rooted stops it.

Both are added to class-built combatants in this mode only.

#### E3. Outnumbered

A Quick Battle: a Vanguard and a Rogue, set apart, each with three Grunts closing in. It asks whether being caught once is survivable, and whether the two feel different.

---

## Playtest and decision

Play **Class: Vanguard**, **Class: Rogue**, **Class: Reaver**, **Skirmish**, **Veterans** and **Outnumbered**, each with the checkbox on and off. Battle reports give rounds, hits and damage for both.

| Question | Good sign | If not |
|---|---|---|
| Did I hold AP back on purpose? | At least once in most battles | Raise attack cost or Winded damage |
| Do dodging and blocking feel different? | You pick targets and positions differently as Rogue and Vanguard | Widen T7's differences |
| Is being caught by three survivable? | Sometimes, and it feels like your play decided it | Escapes, then the stagger limit |
| Are battles too long? | No more than about 1.5 × the rounds with the switch off | Defence −2, then recovery |
| Can I tell what happened? | You can say why someone got Winded | Feed and playback before more rules |

**Then decide:** go on to the core stats spike; retune and replay; or drop it and remove the switch. If it's kept, the switch still goes, and these become the only rules.

---

## Tests

- **Rules:** scenarios take `"staminaRules": true` and per-combatant `stamina` values, and can check `expect.stamina`. At least: dodge against a big blow, block against several light ones, a blow blocked to 0 (Staggered), spending into debt (Winded, not Staggered), two attackers in one tick, recovery from each kind of action, no second stagger, a Winded target taking +4, Rooted dodger, arrow against each kind of block, spell against armour.
- **Switch off:** the whole existing suite, unchanged. That's the check that the prototype is safe to merge.
- **Shared contract cases:** `plan-validation-cases.json` rows for refused Defend and an empty queue.
- **Integration:** the Redis hash round trip; one stamina battle over the hub; rejoining keeps stamina.
- **Client:** forecast, warning, feed wording, bars during playback.
- **E2E:** one test: tick the checkbox, start Class: Vanguard, plan two attacks, see the forecast and a stamina change after the round.

Run the Rules, Api, integration and client suites in parallel; they don't depend on each other.

---

## PR 1 as built (2026-12-25)

All of T1–T9, in `RpgGame.Rules/Stamina.cs` and the resolver. T9 on the real engine, 1,000 seeded fights each, win %:

| | All-out | Mix | One attack | Today's rules | Rounds (mix / today) |
|---|---|---|---|---|---|
| Vanguard v 2 | 69 | **89** | 70 | 53 | 8.3 / 5.0 |
| Vanguard v 3 | 11 | **28** | 12 | 3 | 8.5 / 3.8 |
| Reaver v 3 | 31 | **61** | 19 | 6 | 7.7 / 3.3 |
| Rogue v 2 | 17 | **31** | 23 | 19 | 6.9 / 4.5 |

It agrees with the model, so no retune. Battles run about 1.5–2.3 × as many rounds as today, over the playtest's 1.5 × limit: watch this first.

Details the spec left open:

- **An attack that turns out to be wasted** (target out of reach or already down) still costs its stamina, and its AP doesn't recover any.
- **Parry and Intercept don't fire while Winded,** because a Winded combatant can't defend.
- **A combatant that can't defend gets no Dodge bonuses either,** Parry included. Dodge penalties never lower a defence under 8.
- **Everyone who was standing when the round started and still is recovers.** Someone healed back up mid-round has their half stamina and starts recovering next round.
- `AttackOutcome.Hit` means a **clean hit**; a blocked attack has `Defended = Blocked` and may still carry `Damage`. Battle report hit % therefore counts clean hits, and blocked damage counts as damage.
- The client learns that Defend is off from the phase's AP costs not listing it, as with Call Out. PR 2 has to leave it out there. Until PR 2, `EnemyAi` can still queue a Defend, which does nothing in this mode and recovers as rest.

## PR 2 as built (2026-12-25)

All of P1–P7 and the server half of T8. `Services/StaminaMode.cs` holds the Api's side of the switch and `client/src/app/rules/stamina.ts` the forecast. Try it with the **Stamina rules (prototype)** checkbox, or `/lab?scene=stamina` for every new event.

Where it differs from the plan, or the plan left it open:

- **Tokens have no HP bar** (they do since the [first retune](#first-retune-2026-12-26)), so the stamina bar sits under the token on its own; the tracker's is under the HP numbers. Empty and red means Winded.
- **The checkbox lives in this browser** (`rpg.quickBattle.staminaRules`), and Restart and Play again read it from there. A rejoin gets the rules and everyone's stamina from the server.
- **"Goblin is Staggered and loses their next action this round"**, since the same line is used for the party.
- **Shield Bash II** trades its Stun for impact like Shield Bash and Garrote. The mode adds a sentence to the ability's description and drops the Stun from its tooltip.
- **A prepared reaction isn't in the forecast's cost,** because it pays only when it fires; its tooltip says so.
- **Winded queues are explained, not refused:** the warning also counts the queued attacks that won't happen.
- **The AI drops an attack that would take it to 0 or less** (P7's "too low to pay"), but only at or below half stamina: above half it keeps its whole queue, even if the last swing winds it.
- **A shot into the fog says only hit or miss,** so a blocked or dodged one reads as a miss.
- **Setup hashes don't change** for battles without the mode: stamina values are left out of them.
- **The switch is Quick Battle only.** Sessions run by a GM always use today's rules.

## PR 3 as built (2026-12-25)

All of E1–E3. What the plan left open:

- **Which escape a class has** is `"escape"` in `classes.json`; `PresetCombatant.ProfileFor` adds it to the loadout when the battle uses the stamina rules. Profile-built combatants, enemies included, have none, so the AI never uses one.
- **Hold Fast** resolves before everything else in its tick, so a Winded Vanguard can block the blows of that same tick. A blow can still wind them, just not Stagger them. Its 2 AP count as rest, so it brings back 4 more at the end of the round.
- **Break Away** is a movement ability, so its 2 AP bring nothing back. "Provokes nothing" means opportunity attacks, as with Disengage: a readied Brace or Overwatch still fires.
- **A Staggered combatant can lose its escape,** because it loses its next action whatever that is.
- **The forecast** counts Hold Fast's stamina, and warns about attacks queued before it that you're too Winded to make.
- **Outnumbered** is a blank 32×16 map, each hero with a Grunt 6 cells away on three sides. `/lab?scene=stamina-escapes` shows both escapes used while Winded.

## First retune (2026-12-26)

The first playtest found that damage comes too slowly. **Enemy Defence is down by 2** (Grunt 12 → 10, Brute 11 → 9); the heroes keep theirs. A Grunt is now cleanly hit as often as with today's rules. T9 again, win %:

| | All-out | Mix | One attack | Today's rules | Rounds (mix / today) |
|---|---|---|---|---|---|
| Vanguard v 2 | 74 | **93** | 82 | 53 | 7.5 / 5.0 |
| Vanguard v 3 | 17 | **37** | 24 | 3 | 8.5 / 3.8 |
| Reaver v 3 | 38 | **69** | 29 | 6 | 7.3 / 3.3 |
| Rogue v 2 | 22 | **36** | 35 | 19 | 6.6 / 4.5 |

Battles are up to about 0.8 rounds shorter and still over the 1.5 × limit. For the Rogue, mixing barely beats one attack a round now.

**Bars:** the tracker shows HP and stamina as current / maximum with a bar each, and tokens have an HP bar above the stamina bar. HP bars show without the stamina rules too. A mana bar comes with mana (`EncounterTrackerComponent.vitalsOf`).

---

## Order of work

1. **PR 1** `feat/stamina-rules`: engine and balance test. Nothing visible changes.
2. **PR 2** `feat/stamina-quick-battle`: playable, with AI pacing. The first real playtest.
3. **PR 3** `feat/stamina-escapes`: escapes and Outnumbered. Then the full playtest and the decision.

If PR 2 is already clearly not fun, stop there.

---

## Resolved questions (2026-12-25)

All four accepted as recommended.

1. **Overspending goes into debt** (T4). This changes the agreed souls rule slightly: any stamina left is still enough to act, but the full cost is charged.
2. **+4 damage against a Winded target** (T5). New. Without it, pacing yourself barely paid in the model.
3. **No return to half stamina** after running out (T4). It rewarded burning out.
4. **Cooldowns stay during the prototype,** although we agreed most will go.
