# Sprint — H2.2b: Battle Reports

> **Purpose:** Implementation guide for slice H2.2b. Hand this to Claude Code alongside `CLAUDE.md`. There is no separate design doc: the design decisions are here. Related: `SPRINT_H2_2.md` (the balance harness H1–H5, `AttackMath` F4, Escape E5–E7), `SPRINT_H2_1.md` R1–R3 (results written once), `WORLD_MAP.md` WM6 / WM7 (difficulty labels, the results screen).
>
> **Status:** ✅ **Locked 2026-12-24.** The four decisions with a real alternative were chosen explicitly ([Resolved questions](#resolved-questions-2026-12-24)); the rest were accepted as written. Insight thresholds and strain labels are starting points, tuned without reopening the doc. Note any change made during implementation here, as the earlier sprint docs did.
>
> **Goal:** Every battle leaves a **report**: what each combatant did, how the dice fell, and which choices paid off. It's shown when the battle ends, saved, and can be opened later from a list of past battles. The same numbers, computed by the same code, feed the AI-vs-AI harness, so "how hard is this encounter?" can be answered with data and later turned into a challenge rating.

---

## What exists today

- **The rounds are not saved in enough detail.** `GameEvent` rows for attacks hold attacker, target, damage and HP, but no d20, accuracy, Dodge, ability, round or tick. Hit %, dodge % and die averages can't be worked out from them, so **battles fought before this slice can't get a report**.
- **The resolver already reports nearly everything**: `RoundOutcome` has every roll split into its parts, wasted reasons, heals, conditions, reactions and the resolved queues. Only the source of periodic damage is missing (M4).
- **`Encounter` doesn't record who won or which preset it came from.** The winner is only in the `encounter_ended` event's payload; the preset id is only in Redis.
- **`Encounter.RoundNumber` stays 1 until the battle ends**, so a battle the GM abandons always says "round 1". Fixed here (P4).

---

## Requirements

| # | Requirement | Where | PR |
|---|---|---|---|
| G1 | `BattleStats` in Rules: one round's outcome → counters per combatant, which add up across rounds | M1–M7 | 1 |
| G2 | Each round's stats saved with the round; the report saved with the result, exactly once | P1–P5 | 1 |
| G3 | `GET /api/battles` and `GET /api/battles/{id}` | P6–P7 | 1 |
| G4 | The report on the end-of-battle overlay, for every player and the GM | V1 | 2 |
| G5 | A list of past battles and a full report page | V2–V4 | 2 |
| G6 | Insights: short, specific feedback on each character's choices | I1–I3 | 3 |
| G7 | The harness reports with the same `BattleStats` | D1 | 4 |
| G8 | Measured difficulty per battle and per encounter | D2–D4 | 4 |

**Not in scope:** a predicted challenge rating (D5: it needs PR 4's data first); round-by-round replay of old battles; career statistics per character; sharing a report outside the campaign; XP and loot on the results screen (H2.4 / H2.5 add them to this one).

---

## Decisions

### Metrics (M) — PR 1

#### M1. One pure function

`Rules/BattleStats.cs`: `BattleStats.OfRound(EncounterState start, RoundOutcome outcome) → RoundStats`, holding a `CombatantStats` of plain counters per combatant, and `CombatantStats.Add` to sum them. No percentages are stored, only counts and sums (an average of averages is wrong); percentages are worked out when shown. Rules keeps no dependencies, so the Api and the harness call the same code.

#### M2. What is counted

| Group | Counters |
|---|---|
| **Attacking** | attacks rolled, hits, expected hits (M5), wasted attacks by reason, damage dealt, overkill, falls caused, biggest hit |
| **Defending** | attacks rolled against, misses against, expected hits against, damage taken, times fallen, attacks intercepted for an ally |
| **Dice** | attack d20s: count, sum, and a 20-slot histogram |
| **Support** | healing done, overheal, revives, stabilizes, conditions applied / resisted, damage taken in an ally's place |
| **Economy** | AP available, AP spent, AP on wasted actions, actions blocked, cells moved, rounds standing |
| **Reactions** | opportunity attacks made and provoked (with damage), prepared reactions set / fired |
| **Per ability** | uses, rolls, hits, damage, healing, wasted (basic melee and ranged are listed too) |
| **Swings** | misses turned into hits, and hits into misses, by each modifier (M6) |

Each is also available per round, which gives the report its round chart (V3).

#### M3. Definitions that are easy to get wrong

- **Hit %** = hits ÷ attacks **rolled**. Wasted attacks (out of reach, no line of sight, target already down) never rolled a die; they have their own number. Mixing them in would hide whether the problem was dice or planning.
- **Dodge %** = misses against ÷ attacks rolled against.
- **Attacks that can't miss** (`AttackKind.None`) count for damage, not for hit % or dodge %.
- **Opportunity attacks and prepared reactions** count like any attack, and in their own group.
- **Damage dealt** is damage that took HP off an enemy. The part past 0 HP is **overkill**, kept separately. Damage in a tick is simultaneous, so it's shared out in log order, the order playback runs HP down in; the attack that crosses 0 is credited with the fall. Damage to an ally is counted separately and never as damage dealt.
- **Finishing blows** roll no damage: they count as a hit with 0 damage.
- **Damage dealt by one side equals damage taken by the other**, periodic damage from an ally or no source aside. A test pins this over every scenario (A1).

#### M4. Damage over time

Burning and Poisoned are credited to whoever applied them. `PeriodicOutcome` gains `SourceId` (the resolver has it on the condition). It isn't sent to clients.

#### M5. Luck

Each roll's chance to hit follows from what `AttackRoll` already carries: **P(hit) = clamp((21 + accuracy − Dodge) ÷ 20, 0, 1)**. Their sum is **expected hits**, so "you hit 3 of 8, and should have hit 5.1" separates a bad plan from bad dice. The average d20 is shown too, but expected hits is the better measure: a 9 is a good roll against Dodge 8 and a bad one against 15.

**Expected damage** also needs the average damage of attacks that missed, which nothing reports. It's added in PR 4 through `AttackMath` (`SPRINT_H2_2.md` F4).

#### M6. Swings: which choices mattered

For every roll, each named modifier (high ground, ambush, Channeling, conditions, traits, Parry) is checked: **would the result have been different without it?** A hit with total 14 against Dodge 13 that had +2 high ground is one "miss turned into a hit" for high ground. This is the most direct feedback on a tactical choice, and it needs only data the roll already has. If two modifiers were each decisive, both get credit, so swings aren't added together.

#### M7. Escaped combatants

`SPRINT_H2_2.md` PR 3a adds `Escaped` and `retreat`. Whichever lands second adds them: final status `escaped`, and an escape isn't a fall.

### Saving (P) — PR 1

#### P1. Two tables

| Table | Key | Contents |
|---|---|---|
| `EncounterRoundStats` | (EncounterId, RoundNumber) | `Stats` (jsonb): the round's `RoundStats` |
| `BattleReports` | EncounterId | `WinningSide`, `Rounds`, `EndedAt`, `PresetId`, `MapId`, `SetupHash`, `StatsVersion`, `Totals` (jsonb) |

Rounds are saved as they happen, in the `SaveChanges` that writes the round's `GameEvent`s, so a Redis restart loses nothing and nothing new goes in Redis. `Totals` is their sum plus each combatant's name, side, class or profile, level, start and final HP and final status, so lists and tuning queries don't have to add up rounds. Both cascade when the encounter is deleted.

(Rejected: putting more into `GameEvent` payloads and working the report out from them. It ties the report to a log format with about 20 event types, and the harness has no `GameEvent`s.)

#### P2. Exactly once

The report is written inside `EndOnceAsync`'s transaction, behind the guard that protects character results. A round is already claimed once, and the primary key backs that up.

#### P3. Abandoned battles

They get a report, marked abandoned, so a GM can see what happened. They're left out of every difficulty figure (D3). One abandoned before a round resolved gets none.

#### P4. Encounter

`Encounter` gains `PresetId` (null outside Quick Battle). `RoundNumber` is updated as each round is saved.

#### P5. Setup hash

A hash of the starting combatants (profile snapshots, start HP, positions), map and fog. Two battles with the same hash were the same fight on paper. Without it, win rates would mix battles from before and after a retune of `profiles.json`.

#### P6. REST

- `GET /api/battles?page=&presetId=&outcome=` → newest first: date, name (preset or campaign), map, outcome, rounds, the caller's characters.
- `GET /api/battles/{encounterId}` → totals, rounds and insights.

REST rather than the hub: the overlay and the history page then load the same thing the same way. `EncounterEnded` already carries the encounter id and is sent after the transaction commits, so **no hub contract changes**.

#### P7. Who can see it

Anyone who had a combatant in the battle, and the campaign's GM. Anyone else gets a 404. So does a battle still being fought: its totals would leak through the fog.

✅ Decided: in a **fogged** battle's report, players see their whole party in full, plus the enemies their side saw at some point. Damage from an enemy nobody saw is listed under "Unseen enemies". The GM sees everything.

### Screens (V) — PR 2

#### V1. The end-of-battle overlay

`EncounterResultComponent` keeps its headline and HP / injury lines and gains:
- a **party table**: damage dealt, damage taken, hit %, dodge %, average d20, healing;
- two or three **highlights** ("Most damage: Kestrel, 31");
- a **📊 Full report** button.

The overlay appears at once and the report fills in when it loads; if that fails, the overlay works as it does today with a Retry.

#### V2. Past battles

Route `/battles`, linked from the lobby next to My Characters: the list from P6, filtered by outcome and preset.

#### V3. The report page

Route `/battles/:id`:
1. **Summary:** outcome, rounds, map, and both sides compared.
2. **Combatants:** the party table for both sides, sortable. A row opens its attacks, defence, dice (histogram, expected and actual hits), abilities, AP and swings.
3. **Rounds:** damage dealt by each side per round, falls marked, to show when the battle turned.
4. **Insights** (PR 3).

Percentages always show their counts, "63% (5 / 8)", because a battle has few rolls. Charts are small SVG components; no chart library.

#### V4. Scene Lab

The overlay and the report page's sections get scenes with fixed data, and go through the change loop in `SCENE_LAB.md`.

### Insights (I) — PR 3

#### I1. Rules, not prose

`Api/Reports/BattleInsights.cs`, pure: a list of small rules, each reading the stats and returning a line with a weight. The top three per character are shown. ✅ Decided: everyone who can open the report sees every party character's insights, not only their own. They're worked out **when the report is read**, not saved, so better rules improve old reports too.

#### I2. The first rules

| Rule | Example |
|---|---|
| Wasted attacks | "3 of 7 attacks were wasted: no line of sight." |
| Unspent AP | "Left 5 of 18 AP unspent." |
| Unused ability | "Never used Mend; Bram fell in round 3." |
| Provoked attacks | "Provoked 3 opportunity attacks, for 14 damage." |
| Decisive modifier | "High ground turned 2 misses into hits." |
| Prepared reactions | "Overwatch never fired in 3 tries." |
| Overkill / overheal | "9 of Mend's 16 healing was over max HP." |
| Luck | "Hit 3 of 8; 5.1 expected. The dice, not the plan." |

#### I3. Limits

An insight states what happened and never claims what would have won. A rule needs a minimum sample (luck: 6 rolls or more, and at least 1.5 hits off). Good choices are pointed out as well as bad ones.

### Difficulty (D) — PR 4

#### D1. The harness uses `BattleStats`

`SPRINT_H2_2.md` H4 lists the harness's own tallies (damage dealt and taken, drops, ability uses, hit rate). They become `BattleStats` totals over all runs. H4 says so too (noted there 2026-12-24).

#### D2. Strain: how hard one battle was

Shown on every report, from the party's side:
- **HP lost** as a share of the party's starting HP (net of healing);
- **falls**, as a share of the party;
- **rounds**, and the enemy HP left on a loss.

The label (Easy / Standard / Hard / Deadly) comes from thresholds set with harness data. Until then only the numbers are shown.

#### D3. How hard an encounter is

One battle is an anecdote: a lucky round decides it. An encounter's difficulty is **the spread over many battles with the same setup hash**: win rate with a 95% interval, median HP lost, falls per battle. There are two sources, always shown apart:
- **Harness:** hundreds of runs in seconds, AI on both sides.
- **Real battles:** few, but people playing. The gap between the two shows how much better people play than the AI.

#### D4. Where it's shown

The harness prints it and writes JSON. `--from-db` prints the same table for saved battles. No tuning screen in the app for now.

#### D5. Challenge rating comes after

✅ Decided, so that the right data is collected: **an encounter's rating is the party level at which a standard party wins 70% of the time, losing about half its HP.** The harness finds it by running the encounter against a fixed reference party at levels 1–10. Two things follow:
- It's a rating of an **encounter**, not a monster: four goblins on a hill fort aren't four times one goblin in a field.
- It's only as good as the AI playing the party, so it's worth doing after the `tactical` behaviour exists, and should be checked against real battles.

A quick estimate from profiles alone (damage per round × durability, each side) can be fitted to those ratings later. `WORLD_MAP.md`'s standard / hard / boss labels stay hand-set (Q22); ratings would check them, not replace them.

### All PRs (A)

#### A1. Tests

- **Rules:** `BattleStatsTests`, one case per definition in M3 (overkill shared within a tick, damage and healing in the same tick, Intercept, Parry, finishing blow, periodic source, swings). Over **every scenario**: damage dealt equals damage taken, and HP before − taken + healed = HP after.
- **Api:** the report is written once when two triggers race; abandoned battles; access rules; fog; each insight rule at, above and below its threshold.
- **Integration:** a battle over the hub, then its report over REST for the GM, a player and a stranger (404).
- **Client:** the overlay with a report, loading and failed; the list; the page.
- **E2E:** Training Dummy to victory → the overlay shows the table → Full report → Past battles lists it. With seeded dice, exact numbers.

#### A2. Docs per PR

`CLAUDE.md` (tables, endpoints, routes, `BattleStats`), `ROADMAP_STRATEGIC.md` status, "What changed in PR n" here.

---

## PR plan

| PR | Branch | Contents | Depends on |
|---|---|---|---|
| **1** | `feat/h2.2b-battle-stats` | M1–M7, P1–P7: stats, saving, REST | — |
| **2** | `feat/h2.2b-report-screens` | V1–V4 | 1 |
| **3** | `feat/h2.2b-insights` | I1–I3 | 2 |
| **4** | `feat/h2.2b-difficulty` | D1–D4, expected damage | 1; H2.2 PRs 1 and 5 |

**Order with H2.2:** ✅ Decided: PR 1 goes **before** H2.2 PR 1, PRs 2–3 alongside H2.2 (they need nothing from it and touch little of the same code), PR 4 after H2.2 PR 5. PR 1 goes first because battles are only reportable from the day it lands, and H2.2 PR 5 can then use `BattleStats` instead of writing its own tallies.

---

## Contracts

| Contract | Change | PR |
|---|---|---|
| REST `GET /api/battles`, `GET /api/battles/{id}` | new | 1 |
| Tables `EncounterRoundStats`, `BattleReports`; `Encounter.PresetId` | migration `AddBattleReports` | 1 |
| `PeriodicOutcome.SourceId` (Rules only) | new | 1 |
| Hub contracts, Redis | none | — |

`npm run codegen` after the REST changes.

---

## Resolved questions (2026-12-24)

1. **Enemies in a fogged battle's report (P7):** players see the enemies their side saw; the rest is "Unseen enemies"; the GM sees everything. (Rejected: showing everything once the battle is over, which gives away an ambush the party may face again.)
2. **Insights (I1):** everyone in the party sees the whole report, each other's insights included. (Rejected: insights only for your own characters.)
3. **Order:** PR 1 before H2.2 PR 1; PRs 2–3 alongside H2.2; PR 4 after H2.2 PR 5.
4. **Challenge rating (D5):** the party level at which a standard party wins 70% of the time, losing about half its HP. A starting point, built after this slice.

---

## What changed in PR 1

Branch `feat/h2.2b-battle-stats`: M1–M6, P1–P7. No screens yet: the reports are read over REST.

**Built as planned**, except:
- **P1, columns:** `PresetId`, `MapId`, `EndedAt` and `SetupHash` are on `Encounter` only, not repeated on `BattleReports` (the two are one to one). `BattleReports` has `WinningSide`, `Rounds`, `StatsVersion` and `Totals`. Names, sides and profiles come from `EncounterCombatants`, which already keep a snapshot.
- **P1, seen enemies:** each fogged round also saves which enemies the party saw at any moment, from `RoundSightings`.
- **P4:** `Encounter.RoundNumber` is the round being planned until the battle ends, then the last round. An abandoned battle says the round the GM ended it in, and its report's `Rounds` counts only the resolved ones.
- **P7, "Unseen enemies":** the row has only the attacks these enemies made and took and the damage. It leaves out how many there were, their HP, abilities, AP and movement.
- **P7, Quick Battle:** its user is the campaign's GM on paper but gets a player's view.
- **M2, AP spent** is the cost of the queue, including actions never reached because the combatant fell.
- **M7** (escapes) came with H2.2 PR 3a (2026-12-25): final status `escaped`, outcome `retreat`, no fall counted.

**A battle already under way at the deploy** gets no report: its first rounds were never counted.

**Tests:** `BattleStatsTests`, `BattleReportTests`, `BattleReportHubTests`; every scenario also checks that HP before − taken + healed = HP after, and that damage dealt equals damage taken.

## What changed in PR 2

Branch `feat/h2.2b-report-screens`: V1–V4. Client only; no API or contract change.

**Built as planned**, plus:
- **V1:** the summary also covers abandoned battles. If no round was counted there's no report, and the overlay says so. A tie for a highlight names everyone.
- **V2:** the filters and page are in the URL, so Back returns to the same list. The preset names come over the hub, so if it's unreachable the preset filter offers only "All battles" and the list still works.
- **V3:** sorting works within each side, and "Unseen enemies" stays last. In a fogged report a note says what the enemies' totals leave out. The chart has a table view; a combatant's details leave out everything at zero.
- **V4:** a new scene kind, `ending`: `/lab?scene=battle-end`, `battle-report` and `battle-report-fogged`. `scenes.spec.ts` checks that their numbers add up.

**Not built:** insights (PR 3).

**Tests:** specs for every component, `battle-format.spec.ts`, and E2E: Training Dummy goes from the overlay to the report to the filtered list and back to the battle; the lab's ending scenes.

**Found on the way (fixed right after, in `fix/concurrent-battle-start`):** two unrelated battles started at the same moment can make one fail with "Another battle took one of these characters just now. Try again." `StartEncounter`'s Serializable transaction (H2.1 PR 3) reports every serialization conflict that way. The fix locks only the rows of the characters being taken, so unrelated battles no longer conflict.

---

## What changed in PR 3

Branch `feat/h2.2b-insights`: I1–I3. No migration and no new counters, so battles saved since PR 1 get insights too.

**Thresholds** (`Api/Reports/BattleInsights.cs`; starting points, tune them there):

| Rule | Shown from |
|---|---|
| Wasted attacks | 2, and a quarter of the attacks |
| Unspent AP | 4 AP, and a fifth of what they had |
| Unused heal | an ally fell in a round the healer started standing |
| Unused ability | 4 rounds standing (all unused ones in one line, low weight) |
| Provoked attacks | 2 that did some damage |
| Decisive modifier | 2 results; only the one that decided the most |
| Prepared reactions | 2 prepared: never fired, or (good) fired 2+ and two thirds of the time |
| Overheal | 4 HP, and a third of the healing |
| Overkill | 6 damage, and a third of it (neutral) |
| Luck | 6 rolls, and 1.5 hits off (neutral) |

**Differences from I2:**
- Overheal and prepared reactions are counted per character, not per ability. So the line is "9 of 16 healing went over max HP", without the ability's name, and a reaction is named only if the character used just one kind.
- Attacks that can't miss (Ley Burst) aren't counted as attacks, so for someone who landed one the wasted line leaves out "of 7".
- Each line has a **tone** (good / bad / neutral), shown as an icon with a name, not only a colour.
- The end-of-battle overlay shows each character's first line; the report page shows up to three under "What stood out".
- Enemies get none, for the GM too.

**Tests:** `BattleInsightsTests` (each rule at and below its threshold, the wording, the top three, the whole party's shown to everyone), the hub test's duel, client specs, and the lab's ending scenes in the E2E.
