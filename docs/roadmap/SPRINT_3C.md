# Sprint — Phase 3C: Per-Player Hidden Information

> **Purpose:** Implementation guide for Phase 3C (slices 3C.1, 3C.2, 3C.3). Hand this to Claude Code alongside `CLAUDE.md`. Like `SPRINT_3M.md`, this doc covers a whole **phase**: the three slices share one vision rule, one way of working out who saw what during a round, and one per-viewer delivery path, and each slice builds on the one before it. The decisions are below: V1–V14 for vision and fog, S1–S8 for information sharing, H1–H10 for hidden enemies, A1–A3 for all slices. They are all locked (2026-12-06): treat them as settled and note any change made during implementation here, as the earlier sprint docs did. For the high-level plan see `ROADMAP_STRATEGIC.md` (Phase 3C). The pillar itself is in `GAME_DESIGN.md` ("Per-Player Hidden Information"). Hooks left for this phase are in `ABILITIES.md` ("Perception and concealment"), `ELEVATION.md` §6 (vision and high ground), `LEY_LINES.md` L17 (enemies' affinities) and `SPRINT_3B6.md` (hiding enemy prepared reactions).
>
> **Status:** ✅ Complete. PR 1 (vision & planning fog), PR 2 (per-viewer playback), PR 3 (information sharing) and PR 4 (hidden enemies & ambush) are done, see [What changed in PR 1](#what-changed-in-pr-1), [What changed in PR 2](#what-changed-in-pr-2), [What changed in PR 3](#what-changed-in-pr-3) and [What changed in PR 4](#what-changed-in-pr-4). All decisions locked 2026-12-06: the eight that had real alternatives (V1 downed sight, V2 high ground and vision, V5 fog setting, S1 sharing model, S4 ghost expiry, S8 how to test callout, H3 spot difficulty, H6 ambush bonus) were chosen explicitly, as recommended; the rest were accepted as written.
>
> **Goal:** Each player's screen shows only what their characters can perceive. Every combatant has a **vision range**. Cells beyond it, or out of line of sight (walls, thickets, higher ground: the 3M function), are fogged. Enemies in the fog aren't drawn, and the server never sends them. Different players see different parts of the battle, during planning and during playback. An enemy can walk out of the fog, strike, and vanish again. Allies can **share what they see**, automatically or by spending AP on a **Call Out**, and what you no longer see stays on the map as a fading **last known position**. Enemies can also be **hidden**: invisible even inside your vision until someone spots them or they attack, which makes real ambushes possible. The GM always sees everything. Each piece can be tried in a new Quick Battle, and 3C.2 in a two-player session.

---

## Requirements

| # | Requirement | Where | Slice | PR |
|---|---|---|---|---|
| G1 | Every combatant has a vision range (`VisionRange` on the combat profile, overridable per preset) | V2, V3 | 3C.1 | 1 |
| G2 | One vision rule (range + line of sight + height) in Rules, mirrored on the client and pinned by shared fixtures | V2, V4 | 3C.1 | 1 |
| G3 | Fog of war: each player sees only cells their characters see. The map itself (terrain, heights, ley points) stays public | V1, V4 | 3C.1 | 1 |
| G4 | Fog is an encounter setting (GM toggle, preset flag). With fog off, everything behaves exactly as today | V5 | 3C.1 | 1 |
| G5 | The server sends each viewer only what that viewer may know: encounter start, planning phase, lock-ins, spawns | V8, V11 | 3C.1 | 1 |
| G6 | Plans are validated against what the planner knows. A rejection never reveals an unseen enemy | V9 | 3C.1 | 1 |
| G7 | Resolution playback is filtered per viewer: enemies appear and vanish mid-round, unseen attackers are anonymous, feed lines match | V6, V7, V10 | 3C.1 | 2 |
| G8 | The GM sees everything, and can overlay the party's vision | A1 | 3C.1 | 1 |
| G9 | Information sharing: an encounter setting deciding whether allies share sight; a **Call Out** action | S1–S3 | 3C.2 | 3 |
| G10 | Stale intel: last known positions of enemies out of sight, drawn differently from fresh sightings | S4–S6 | 3C.2 | 3 |
| G11 | Hidden combatants: invisible to enemies until spotted or they act; set by preset, by the GM, or with a Hide ability | H1–H5 | 3C.3 | 4 |
| G12 | Spotting checks with a `Perception` profile value; an ambush bonus for attacking from hiding | H3, H6, H7 | 3C.3 | 4 |
| G13 | Enemy AI: copes with hidden combatants (its own and the party's) | V13, H8 | 3C.3 | 4 |
| G14 | Rules scenarios and shared fixtures for vision, sightings and spotting | A2, A3 | all | 1–4 |

**Not in scope:** the AI respecting fog (it keeps seeing every position until 3D.1: V13); hidden traps and hazards (3D.4); vision-changing conditions and abilities (Keen Eye, Smoke, Blinded: the condition vocabulary gets a `vision` modifier only if content needs it, see **Not in this phase**); light and darkness on maps; AoE into fog (4.1); GM reveal / hide overrides mid-fight (4.3); reconnecting mid-encounter (Phase 5; there is no state resync today). See **Not in this phase**.

---

## Decisions

All decisions are locked (2026-12-06). ✅ **Decided** marks the ones chosen explicitly (each as this doc recommended); the rest were accepted as written.

### Vision & fog of war (3C.1)

#### V1. Who is a viewer, and what they see

- **The GM sees everything**, always. GM screens get today's full payloads.
- **A player sees what their own characters see.** A viewer is a **user**, not a character: someone controlling several characters (Quick Battle, or a player with two heroes) sees the union of their characters' sight. In 3C.2 sharing can widen this to the whole party (S1).
- **Allies are always visible to each other** (position, HP, conditions, status) for the whole phase. Only **enemies** can be fogged. *Why:* the party knows where its own members are and how they're doing; hiding allies would make the pillar's "even ally status can differ" true but adds a lot of UI for little tactics. Revisit if a campaign setting wants it.
- **Quick Battle's user is a party viewer.** Quick Battle makes its user the campaign's GM (`QuickBattleService`), so the server must not treat that membership as "sees everything". The viewer role comes from the encounter: a Quick Battle encounter has no GM viewer. (The client already shows the player view there: `isGm` is false.)
- **Who gives sight:** standing characters see with their full vision. **Downed and Stable characters see only adjacent cells** (vision 1: they're on the ground but can still see who stands over them, which matters for rescues). The dead see nothing. ✅ Decided (rejected alternative: the downed see nothing at all).

#### V2. The vision rule

Viewer V at cell `a` sees cell `b` when:

1. `b` is within V's **vision range** of `a` (Chebyshev, like every range in the game), plus the **height bonus**: +1 for each level `a` is above `b`, at most +3 (`Elevation.RangeBonus`, the same bonus ranged attacks get, `ELEVATION.md` §5.6). ✅ Decided: `ELEVATION.md` left "does high ground extend vision?" to this sprint. Yes, reusing the range bonus, so climbing a tower is a reason to scout.
2. **and** `LineOfSight.Clear(map, a, b)` (3M PR 3/6: walls, thickets and taller cells block; combatants never do).

A viewer always sees its own cell, and an adjacent cell unless line of sight between them is blocked (two wall corners). It's one function, `Vision.Sees(map, from, visionRange, to)` in a new `Vision.cs`, used everywhere (server and client twin). It doesn't take combatants, so it's cheap and easy to test.

Effective vision range: `CombatProfile.VisionRange`, through `ConditionMath` like movement and AP (no shipped condition changes it, V3). Where vision is measured from: wherever the viewer stands at that moment (V6).

#### V3. Vision range values

A new profile value **`VisionRange`** (cells, 1–20), `visionRange` in `profiles.json`, `vision` as a battle-preset override. Starting numbers (retune after playtesting):

| Profile | Vision |
|---|---|
| Scout | 10 |
| Skirmisher | 8 |
| Bruiser | 6 |
| Grunt | 7 |
| Brute | 6 |

Stored on `CombatProfileValues.VisionRange` (`int?`, null = the default 8, so old rows read sensibly). Migration `AddVisionRange` (model snapshot only, like `AddConditionResist`). *Note:* basic ranged attacks have no range limit (`ROADMAP_STRATEGIC.md` tuning), so a Scout with vision 10 and an archer with vision 6 behave differently: the archer can shoot what it sees, and in 3C.2 what its allies report (S5).

#### V4. The map is public; the client draws the fog itself

- **Public:** map size, terrain, heights, ley points (`MAGIC_SYSTEM.md` and `LEY_LINES.md`: ley points are always visible), allies.
- **Private:** enemy positions, identities, HP, conditions, plans and anything that happens to them out of sight.
- Since everything the fog is drawn *from* (the map and your own positions and vision ranges) is already on the client, **the client computes its own visible cells** with a TypeScript twin of `Vision.Sees` (`client/src/app/rules/vision.ts`), pinned to the server by **`contracts/vision-cases.json`** (the same pattern as `pathfinding-cases.json` and `line-of-sight-cases.json`, `SPRINT_3M.md` M12). The **server decides which enemies each viewer receives**; the client never gets data to hide.
- **This drops the roadmap's `visibility:{encounterId}:{characterId}` Redis key.** Visible cells can be recomputed from positions at any time and reveal nothing secret, so there's nothing to store. `MapDto.FogOfWar` (unused since Phase 2) is removed.
- **Fog drawing:** cells nobody in your view sees get a dark overlay on the canvas (`map-render.ts`); terrain and ley glow stay readable underneath. There's no "explored" state: the map is public, so there's nothing to discover.

#### V5. Fog is an encounter setting ✅ Decided

- `Encounter.FogOfWar` (bool, migration `AddFogOfWar`) and `fogOfWar` in the Redis active encounter.
- **GM encounters:** a "Fog of war" checkbox next to the map picker; `StartEncounter(joinCode, mapId, fogOfWar)`. Default **off in PR 1** (planning is filtered but playback isn't yet), **on from PR 2**.
- **Quick Battle presets:** `"fog": true` opts in; the default is false, so every existing preset, the scenarios behind them and the E2E specs stay as they are. New presets in this phase opt in. Flip the default once the old presets have been reviewed (they'd need enemies placed within sight, or E2E helpers that wait for them).
- **With fog off nothing changes:** one group send, today's payloads byte-for-byte. That's what keeps the existing characterization, integration and E2E tests green while this phase lands.

*Alternative:* fog always on (it's a pillar). Rejected for now because every existing preset and E2E spec assumes the enemies are on screen.

#### V6. When something counts as seen

Positions change during a round, and the viewer's own characters move too. Seeing is checked at fixed **moments**, from where everyone stands at that moment:

- **Planning:** positions at the start of the round.
- **During resolution**, per tick: the **start of the tick**, **after each movement step** (the lockstep steps where reactions are checked, `SPRINT_3B6.md` X3), and the **Attack phase** (positions after movement, which is when attacks, heals and effects happen).
- **End of round:** final positions (periodic effects, bleedout, expiries, and the next planning phase).

A Rules helper, `RoundSightings`, rebuilds every combatant's cell at every moment from the start state and the `RoundOutcome` (movement paths are lockstep, so a path's index is its step) and answers `Seen(viewerSources, combatantId, moment)`. It's pure and doesn't change `RoundResolver`. Cost: ≤ 60×60 map, a few dozen combatants, a handful of moments per tick; each check is one `Vision.Sees` per (viewer character, enemy) pair. Cheap.

#### V7. A resolution, redacted per viewer

The Api builds one `ResolutionPayload` per viewer from the full one, with a new `ResolutionViewFilter` (`internal static`, pure), before feed text is formatted:

| Record | What a viewer gets |
|---|---|
| `MovementResult` | Allies' moves in full. An enemy's move only for the steps where it was seen: `Path` keeps only seen cells, and a new `PathSteps` gives each kept cell its step, so playback knows where the gaps are. A move never seen is dropped. `FinalPosition` only if seen at the end |
| `AttackResult` | Attacker and target both unseen at the Attack phase → dropped. Attacker unseen, target seen → attacker id and name null ("an unseen enemy"); the roll keeps the d20 and total but not the attacker's accuracy breakdown. Target unseen (an ally shooting into the fog) → target id null, no HP, damage hidden: only hit / miss |
| `HealResult`, `ConditionResult`, `AbilityUseResult` | Same rule as attacks (healer / caster and target) |
| `ReactionResult` | Same rule, at the step it fired on. A prepared reaction is visible to the other side only when it fires (V10) |
| `WatchingResult`, `UnusedReactions` | Watcher's own side only (V10) |
| `BlockedActionResult` | If the blocked combatant is seen at the start of the tick |
| `Queues` | Own side in full. An enemy's queue entries only for ticks in which it was seen at some moment; unseen ticks are omitted (not sent as placeholders, which would reveal queue length) |
| `UpdatedCombatants` | Allies, plus enemies seen at the end of the round |
| `DefeatedCombatantIds`, `RevivedCombatantIds` | Allies, plus enemies seen at that moment |
| `Periodic`, `EndOfRound`, `ExpiredConditions` | Allies, plus enemies seen at the end of the round |

- **Feed text** is formatted from the redacted records. The GM's lines are **byte-for-byte today's** (`ResolutionFeedFormatter` is pinned by the characterization tests). New wordings for viewers: "An unseen enemy hits Mira for 4 damage (HP: 12 → 8)", "Kestrel's shot at an unseen enemy hits", "Kestrel's shot at an unseen enemy misses". Keep result records plain (no pre-formatted text that holds hidden facts), as `ABILITIES.md` asked.
- **Event log and Redis** are unaffected: persistence always writes the full truth.
- *Rejected alternative:* filter whole entries only (drop anything involving an unseen enemy). Simpler, but then an archer shooting from beyond your vision would deal damage the feed doesn't explain.

#### V8. Other broadcasts that leak

| Broadcast | Today | With fog |
|---|---|---|
| `EncounterStarted` | every combatant + every position | per viewer: allies + enemies seen at the start |
| `PlanningPhaseStarted` | every combatant's row | per viewer: allies + seen enemies |
| `PlayerLockedIn` | names of everyone locking in, incl. AI monsters | enemies' lock-ins go to the GM only; players see their own side's lock-ins (the banner counts the party) |
| `MonsterAdded` (mid-fight) | everyone | the GM + viewers who see the spawn cell |
| `CombatantDefeated` | everyone | per viewer, as V7's `DefeatedCombatantIds` |
| `ActionRejected` | — | must never name or locate an unseen enemy (V9) |
| `EncounterEnded` | everyone | unchanged |

`BROADCAST_TIMING` on the client doesn't change: no new broadcasts in PRs 1–2.

#### V9. Planning against what you know

- **Targets:** `PlanningService` accepts a target id only if it's an ally or an enemy the planner's view knows (seen now; in 3C.2 also recent intel, S5). Anything else is rejected with the same message as an id that doesn't exist ("Unknown target."), so probing ids reveals nothing.
- **Paths and budgets:** `PlanValidator` measures moves and Charge estimates with the **positions the planner knows**: the Api passes a filtered position map, so unseen enemies don't block a planned path. A plan through an unseen enemy is accepted; at resolution it's blocked as usual (`SPRINT_3M.md` B1), and the blocker becomes visible at that step (it's adjacent).
- **Resolution uses the truth**, as always. Range and line of sight are checked at resolution from real positions (an enemy that walked out of sight → `no_line_of_sight`, as today).
- The client's move preview is a forecast from what you see; its tooltip already says enemies may move.

#### V10. Enemy intent stays private

- A **prepared reaction** (`SPRINT_3B6.md` X11 deferred this here) is shown only to the watcher's side: the 👁 badge, the "prepares Brace" line and "goes unused". The other side learns about it when it fires, and only if it sees the watcher then.
- **Enemies' ley affinities** (`LEY_LINES.md` L17): still shown for enemies you see (they're profile facts, like an enemy's abilities). Unseen enemies send nothing.
- Ally planning visibility (allies see each other's queues) is unchanged.

#### V11. Delivery: one SignalR group per viewer

- `JoinSession` / `StartQuickBattle` add the connection to `session:{sessionId}` (as now) **and** to a viewer group: `session:{sessionId}:gm` for the GM, `session:{sessionId}:user:{userId}` for each player. `Clients.User` isn't used, because a user can be in several sessions.
- A new `IViewerBroadcaster` (used by `RoundOrchestrator` and `GameHub`) sends a broadcast to every viewer group with that viewer's payload when fog is on, and to `session:{sessionId}` with the one payload when it's off. Viewers come from the Redis active encounter's combatants (`userId`) plus the GM.
- One viewer per user means one filtered payload per player in the session, built once per round. Fine for the 2–6 players in a session.

#### V12. Where the code lives

- **Rules** (pure, as always): `Vision.cs` (`Vision.Sees`, `Vision.RangeOf(combatant)` through `ConditionMath`), `RoundSightings` (V6), and in PR 4 `CombatantState.Hidden` and spotting in `RoundResolver`. Rules never formats or filters payloads.
- **Api:** `ViewerScope` (who a viewer is and which combatants give it sight; GM = everything), `ResolutionViewFilter` (V7), `PlanningViewFilter` (V8 rows, V9 positions), `IViewerBroadcaster` (V11).
- **Client:** `rules/vision.ts` (twin), a `visibleCells` selector on `MapState`, fog in `map-render.ts`, playback handling gaps in paths (V14).

#### V13. Enemy AI and fog

The AI keeps planning from every position in 3C. The roadmap puts "target only what the AI's side can see" in **3D.1**, and an omniscient AI in a fogged battle feels fair enough to the players (they can't see its plan either). The one exception is **hidden** party members (H8): the AI ignores them, or 3C.3's Hide would do nothing against AI enemies.

#### V14. Client

- **Fog layer:** `map-render.ts` darkens cells outside `visibleCells`. The viewport's legend gains a "Fogged — out of sight" entry when fog is on. Tooltips on fogged cells add "Out of sight".
- **Tokens:** only combatants in the store are drawn, so unseen enemies simply aren't there. During playback (PR 2), an enemy's token **fades in** at the first step it's seen and **fades out** after the last, leaving a "last seen" ghost for the rest of the round (S4 makes ghosts persist).
- **Tracker:** lists allies and the enemies you know of. It never shows a count of unseen enemies.
- **Unseen attackers:** an attack from an unseen enemy shows a red edge flash on the target and "⚔ -4 from the fog".
- **GM:** a **👁 Party vision** toggle overlays the party's fog on the GM's full view (computed client-side from the party's positions, A1).

### Information sharing (3C.2)

#### S1. Sharing model: an encounter setting ✅ Decided

The roadmap's open decision: auto-share within range, manual callout costing AP, or full share. Decided: an encounter setting **`intelSharing`** with two modes:

- **`shared`** (default): every party viewer sees what any party member sees. The party fights as one picture, which is how Quick Battle already feels (one user, every character). Fog still hides what *nobody* sees.
- **`callout`**: each player sees only their own characters' sight (V1), plus what allies **Call Out** (S2). Communication costs AP, so the scout's information is worth something only if they spend time sharing it.

GM toggle next to "Fog of war" (only with fog on), preset field `"intel": "shared" | "callout"`. Stored on `Encounter.IntelSharing` (migration `AddIntelSharing`) and the Redis active encounter.

*Rejected for now:* proximity auto-share (allies within N cells share sight). It needs a `ShareRange` value, which was Influence's only combat job; with no stats it's a number with no decision attached (`ROADMAP_STRATEGIC.md`, deferred stats). It can come back as a third mode.

#### S2. Call Out

- A new basic action, `ActionType.CallOut`, wire `"call_out"`, **1 AP**, no target. Only allowed in `callout` encounters (`PlanValidator`: "Call Out isn't used in this encounter."; it isn't in `apCosts` otherwise).
- It resolves in its tick's **Effects phase**: everything the caller sees at that tick's Attack-phase moment (V6) is **reported to every ally**, wherever they are (no range: no Influence to lean on). A report is, per enemy, its name, cell, status and the round and tick.
- Stunned blocks it like any action. It never reveals a Hidden enemy the caller hasn't spotted (H1).
- **Feed:** to allies, "Kestrel calls out: Goblin Archer at (14, 3), Ogre at (12, 6)". To enemies who see the caller: "Kestrel shouts a warning". The AI never calls out (its side sees everything, V13).
- *Alternative:* an ability rather than a basic action (only some profiles have it). Chosen: a basic action, like Stabilize: everyone can talk.

#### S3. The AI doesn't use intel

Nothing changes for the AI until 3D.1.

#### S4. Last known positions (stale intel)

Each party viewer keeps a list of **last known enemy positions**: `{ combatantId, name, cell, round, tick, source: "seen" | "reported", reporterName? }`.

- When an enemy leaves your sight (V6, end of its last seen moment), its ghost stays where you last saw it: a dashed, faded token, "Last seen round 3". A reported enemy's ghost says "Reported by Kestrel, round 3".
- A ghost goes away when you see that enemy again (anywhere), when you see its cell empty, when you learn it died, or after `RulesConfig.IntelExpiryRounds` (3) rounds. ✅ Decided (3 rounds).
- Fresh sightings are normal tokens; ghosts are clearly not. In `shared` mode the whole party shares one list.

#### S5. Planning against intel

An enemy with intel from the **last resolution** (seen or reported during the round just played) can be targeted by id in the next planning phase, even if nobody sees it now. Resolution checks range and line of sight from its real position, so if it moved, the attack is wasted as usual. Older ghosts can't be targeted. *Why:* this is what makes a Call Out worth AP: the archer can shoot at what the scout reported.

#### S6. Storage

New Redis hash **`encounter:{encounterId}:intel`**: field = viewer key (`user:{userId}`, or `party` in `shared` mode), value = JSON list of S4 entries. Written by `ResolutionService` after each round, from `RoundSightings` (the last moment each enemy was seen) and the round's Call Outs. Cleared with the rest of the encounter state. This replaces the roadmap's `shared_intel:{encounterId}:{characterId}`: per viewer rather than per character (a user commands several characters), and one hash per encounter like cooldowns and conditions.

#### S7. Wire format

`PlanningPhaseStarted` gains **`Intel[]`** (per viewer: that viewer's ghosts); `ResolutionPayload` gains **`CallOuts[]`** (`{ callerId, callerName, tick, reported: [{ combatantId, name, cell, status }], feedText }`), redacted per viewer like the rest (only allies see what was reported).

#### S8. How to try it ✅ Decided

Quick Battle can't show `callout` mode: its one user sees all their characters. Decided: test 3C.2 in a GM + two-player session (the manual smoke test and a two-context E2E, like `combat-loop.spec.ts`). *Alternative:* a Quick Battle option where the view follows the **selected** character only, so one person can rehearse callouts. It's client-side over data the server already sent (fine in a single-player battle), but it's extra UI; add it only if two-browser testing proves too slow.

### Hidden enemies & ambush (3C.3)

#### H1. Hidden is a state, not a condition

- `CombatantState.Hidden` (bool) in Rules; Redis set **`encounter:{encounterId}:hidden`** (combatant ids; the roadmap's `isHidden`). A Hidden combatant isn't seen by its **enemies** even inside their vision, until it's spotted (H3) or reveals itself (H4). Its own side sees it: a translucent token and a "Hidden" chip.
- *Why not a condition:* conditions are public chips with a duration in rounds (`SPRINT_3B4.md` C5), and Hidden is neither: it's secret and ends on events. `ABILITIES.md`'s Concealed / Revealed conditions (Smoke, Keen Eye) still fit later as vision modifiers.
- Spotted means spotted by the whole enemy side: Hidden is cleared, and normal fog applies from then on.

#### H2. Where Hidden comes from

- **Presets:** `"hidden": true` on a combatant.
- **The GM:** `AddMonster(joinCode, monsterName, isAiControlled, profileId, hidden)`; staged monsters' JSON gains `hidden`. A checkbox in `GmFlowComponent`. (The roadmap's "GM sets hidden state during encounter setup".)
- **A Hide ability:** `hide` (1 AP, cooldown 2, target self, new effect kind `hide`, resolved in the Effects phase). Wasted (`seen`) if any standing enemy sees the user at that moment: you can't hide in plain sight. The Scout gets it, and so does a new goblin variant for the Ambush preset.

#### H3. Spotting

- At the **end of each tick** (after the Effects phase), each Hidden combatant is checked against each standing enemy that would see it (`Vision.Sees`):
  - **adjacent** → spotted automatically;
  - otherwise **d20 + Perception ≥ `RulesConfig.SpotDifficulty`** (15). ✅ Decided (15).
- Order: hidden combatants in combatant order, spotters in combatant order; the first success spots it and the rest aren't rolled.
- **Dice are rolled only when there's a Hidden combatant and a candidate spotter**, so no existing dice sequence changes (as with `ConditionResist`, `SPRINT_3B4.md` C9). Document the order in `Scenarios/README.md`.
- Reported in `TickOutcome.Spotted` (`{ hiddenId, spotterId, roll?, automatic }`). Feed: "Kestrel spots Goblin 3!".
- *Alternative:* a per-combatant `Stealth` value as the difficulty. Not needed until there's content that's stealthier than other content; the preset could add it later.

#### H4. Revealing yourself

A Hidden combatant reveals itself when **its attack or enemy-targeting ability resolves**, or when **its prepared reaction fires**: it's visible from that moment (and its attack gets the ambush bonus, H6). Moving, Defend, healing or buffing allies and Call Out don't reveal. Periodic damage doesn't either.

#### H5. Hidden during resolution

- Enemies can't target it. At planning its id is unknown (V9). At resolution, a target that went Hidden earlier in the round (Hide at tick 1, attacked at tick 3) → wasted, `target_hidden`.
- `auto` targets (Cleave) skip it. It provokes no opportunity attacks and triggers no Brace, Overwatch or Intercept: nobody noticed it.
- It still occupies its cell: an enemy whose path runs into it is blocked (B1), and since that enemy is now adjacent, it's spotted at the end of the tick.

#### H6. Surprise: the ambush bonus

- An attack made while Hidden gets **+2 to hit** (`RulesConfig.AmbushAccuracy`), reported as `AttackRoll.AmbushAccuracy` and "(+2 ambush)" in the feed and the timeline, like `HeightAccuracy`. The target's attack triggers (Parry, Intercept) don't fire against it.
- **No surprise round.** Simultaneous planning already gives the ambusher the edge: the party simply doesn't know to plan against it.
- ✅ Decided: +2 (rejected alternatives: the target's Dodge counts as 0 against it, or extra damage).

#### H7. Perception values

A new profile value **`Perception`** (spotting bonus, 0–10), `perception` in `profiles.json`, a preset override. Starting values: Scout 3, Skirmisher 1, everyone else 0. Stored as `int?` (null = 0). Migration `AddPerception` (model snapshot only).

#### H8. Enemy AI and hidden combatants

- The AI **ignores enemies hidden from its team**: they aren't targets, threats, or reasons to Brace. It still can't walk through them (the resolver blocks it).
- A **Hidden AI combatant holds** (empty queue, which doesn't reveal it) until an enemy is within reach of an attack or Charge this round; then it attacks from hiding, ambush bonus included. One with Hide that was spotted uses it when no enemy sees it.

#### H9. The moment of discovery

Playback: a spotted token fades in with "❗ SPOTTED"; an ambusher's first strike shows "AMBUSH!" on the attacker. The tracker adds the enemy from then on.

#### H10. Storage summary

Redis: `encounter:{encounterId}:hidden` (set). Postgres: the profile's `Perception` (snapshot) and the ability snapshot's `hide` effect (migration `AddHiding`, model snapshot only). Staged monsters' JSON gains `hidden`.

### All slices

#### A1. The GM's view

Unfiltered, as today, plus the **👁 Party vision** overlay (V14) and, from PR 4, Hidden enemies drawn translucent with their chip.

#### A2. Scenarios

The scenario format gains: `vision`, `perception` and `hidden` on combatants; `expect.seen` (per viewer side, at the end of the round, which enemies are seen); `expect.sightings` (per tick and moment, for `RoundSightings`); event-log lines `t2 Kestrel spots Goblin 3: 17 ≥ 15`, `t2 Goblin 3 spotted (adjacent)`, `t3 Goblin 3 reveals itself`. Fog filtering of payloads is tested in the Api, not in scenarios.

#### A3. Shared fixtures

`contracts/vision-cases.json`: map rows (terrain + heights) or a blank grid, from, vision range, to, `sees`. Run by `VisionTests.SharedCase` and `vision-cases.spec.ts`. A new vision rule: add rows here first.

---

## Order of work

1. **PR 1 and PR 2 are 3C.1.** PR 1 delivers fog for planning (who's drawn, what you can target), the vision rule and the per-viewer delivery path. PR 2 filters playback. Between them, a fogged encounter still plays back unfiltered, so GM encounters keep fog off by default until PR 2 (V5), and only the new Fog preset opts in.
2. **PR 3 (3C.2)** needs PR 2's sightings to know when an enemy was last seen.
3. **PR 4 (3C.3)** needs PR 2 (a hidden enemy appearing mid-round is a playback event) but not PR 3. It can go before PR 3 if ambushes are wanted sooner.

Follow the design loop for each PR: rules + scenarios first (`dotnet test server/tests/RpgGame.Rules.Tests`), then server, then client, then E2E.

---

## PR plan

| PR | Slice | Delivers | Requirements |
|---|---|---|---|
| **1. Vision & planning fog** | 3C.1 | `VisionRange`, `Vision.Sees` + twin + fixtures, fog setting, viewer groups, filtered encounter / planning / lock-in / spawn broadcasts, planning against what you know, fog drawing, GM party-vision overlay, **Fog** preset | G1–G6, G8, G14 |
| **2. Per-viewer playback** | 3C.1 | `RoundSightings`, `ResolutionViewFilter`, redacted feed lines, enemies appearing and vanishing mid-round, prepared reactions private, fog default on for GM encounters | G7, G14 |
| **3. Information sharing** | 3C.2 | `intelSharing` modes, Call Out, last known positions, planning against intel | G9, G10, G14 |
| **4. Hidden enemies & ambush** | 3C.3 | Hidden state, presets / GM / Hide ability, spotting with `Perception`, revealing, ambush bonus, AI rules, **Ambush** preset reworked | G11–G14 |

---

## PR 1 — Vision & planning fog (3C.1)

### Rules (`server/src/RpgGame.Rules/`)

- `Model.cs`: `CombatProfile.VisionRange` (default 8).
- `Vision.cs`: `Vision.Sees(map, from, visionRange, to)` (V2: Chebyshev range + `Elevation.RangeBonus`, then `LineOfSight.Clear`); `Vision.RangeOf(combatant)`; `Vision.SeenBy(state, sourceIds)` → the enemy ids those sources see at the state's positions (Downed / Stable sources see adjacent cells only, V1).
- `ConditionMath.EffectiveVisionRange` (no shipped condition changes it; the hook keeps it in one place).
- `PlanValidator`: unchanged signature. The Api passes it the planner's view (V9).

### Server (`server/src/RpgGame.Api/`)

- `profiles.json` / `CombatProfileValues` / `CombatProfileCatalog`: `visionRange` (1–20); preset override `vision`; `BattlePresetCatalog`: preset `fog` (bool). Migration `AddVisionRange`.
- `Encounter.FogOfWar` (migration `AddFogOfWar`); `ActiveEncounter.FogOfWar` in Redis; `StartEncounter(joinCode, mapId, fogOfWar)` (default false); Quick Battle copies the preset's `fog`.
- `ViewerScope`: viewers of an encounter (GM unless Quick Battle; one per player user), each viewer's sight sources (V1), `Knows(viewer, combatantId)`.
- `PlanningViewFilter`: per-viewer `PlanningCombatantDto` rows and positions; `EncounterLaunch` builds per-viewer `EncounterStartedPayload` / `PlanningPhaseStartedPayload`.
- `IViewerBroadcaster` (V11): viewer groups joined in `GameHub.JoinSession` / `StartQuickBattle`; `RoundOrchestrator` and `GameHub` send through it. Enemy lock-ins → GM group only (V8). `MonsterAdded` → GM + viewers who see the spawn.
- `PlanningService`: targets must be known to the planner (V9: "Unknown target."); `PlanValidator` gets the planner's positions (allies + seen enemies).
- **Resolution** is still sent unfiltered in this PR (V5, Order of work).
- `MapDto.FogOfWar` removed (V4).

### Hub contracts (`Contracts/Hub/`, then `npm run contracts:hub`)

| Record | Change |
|---|---|
| `PlanningCombatantDto` / `CombatantDto` | + `VisionRange` (and `Perception` with a default of 0, used from PR 4, so the shape changes once) |
| `EncounterStartedPayload` | + `FogOfWar`, + `IntelSharing` (`"shared"` until PR 3) |
| `MapDto` | − `FogOfWar` |
| `MovementResult` | + `PathSteps?` (PR 2; null = every step, so fog-off payloads stay as today) |
| `AttackResult` / `HealResult` / … | attacker / target ids and names nullable (PR 2) |

Add every PR 1–2 field now so the wire changes once, as earlier slices did. `ContractShape` in the integration tests learns the new fields.

### Client (`client/src/app/`)

- `rules/vision.ts` (twin of `Vision.Sees`); `vision-cases.spec.ts` runs `contracts/vision-cases.json`.
- `MapState`: `fogOfWar`; `visibleCells` selector (the viewer's allies' positions and vision ranges, `MapState.grid`); GM: everything visible unless the party-vision overlay is on.
- `map-render.ts`: the fog overlay (V4, V14); legend entry; fogged-cell tooltip.
- `grid-highlights.ts`: highlights and target hints only for combatants in the store (already true once the server stops sending them; check the threat preview and ghost logic don't assume every enemy is present).
- `GmFlowComponent`: "Fog of war" checkbox; `QuickBattlePanel`: a 🌫 badge when the battle is fogged.
- `RoundBanner`: lock-in count over your own side only when fogged.
- Builders: `visionRange` default 8; `fogOfWar: false`.

### Content

New map **`night-camp.json`**: a camp ringed by walls and thickets with two approaches; and preset **Fog** (`"fog": true`): Scout ahead on a rise (vision 10 + height), Bruiser behind a wall, goblins spread through the thickets so round 1 shows a different picture for each character's position. The E2E needs one enemy the party sees and one it doesn't.

### Tests

- **Rules:** `VisionTests` (range, height bonus, walls / thickets / taller cells via line of sight, adjacent-past-corners, Downed sight) + the shared fixtures; scenarios get the `vision` field (no behaviour change: vision doesn't affect resolution).
- **Api:** `ViewerScopeTests` (GM vs player vs Quick Battle user; several characters per user); `PlanningViewFilterTests`; `PlanningServiceTests` (an unseen target id → "Unknown target."; a path through an unseen enemy is accepted); `BattlePresetCatalogTests` (`fog`, `vision`); fog-off payloads unchanged (characterization tests untouched).
- **Integration (`Hub/`, two `HubClient`s, as `CLAUDE.md` foresaw):** GM + player in a fogged encounter: the player's `EncounterStarted` / `PlanningPhaseStarted` omit the unseen monster, the GM's include it; an AI monster's `PlayerLockedIn` reaches only the GM; the player's `PlanAction` at the unseen monster's id is rejected with "Unknown target.".
- **Client:** `vision-cases.spec.ts`, `visibleCells` selector, fog in `map-render`, the GM overlay.
- **E2E:** `quick-battle.spec.ts`: start **Fog**, the seen goblin has a token and the unseen one doesn't; a fogged cell's tooltip says "Out of sight".

**Done when:** in the Fog Quick Battle, the planning screen shows only the enemies your party sees, fogged cells are dark, a target you can't see can't be planned against (and the server agrees), and a GM + player session shows the GM everything and the player only their character's view.

---

### What changed in PR 1

Built as planned, with these differences:

- **One migration**, `AddVisionAndFogOfWar` (`Encounter.FogOfWar`). `visionRange` lives in the profile JSON, so it needed no column. This replaces `AddVisionRange` + `AddFogOfWar`.
- **Viewer groups are per user:** `session:{sid}:user:{uid}`, which every connection joins in `JoinSession` / `StartQuickBattle`. The GM's group is the GM user's group. `ActiveEncounterEntry.GmUserId` records who that is (null in Quick Battle, which has no GM viewer), so there's no separate GM group. Viewers are the connected users, plus owners of party combatants, plus the GM.
- **Fog off is unchanged:** one send to `session:{sid}`, as before. `ViewerBroadcaster` loads the full state (`EncounterStateLoader`) and filters only when the encounter is fogged.
- **"Unknown target."** replaces "Target combatant not found." for every missing target, fog or not. That way a planner can't tell a hidden enemy from a wrong id.
- **Lobby staging** (`MonsterAdded` before the encounter starts) still goes to the whole session, because the GM announces the roster at the table. The integration tests' leak check starts at `EncounterStarted`. Mid-fight spawns are filtered.
- **Deferred to PR 2:** `MovementResult.PathSteps` and the nullable ids/names on results. They only matter once playback is filtered, so the wire changes there instead.
- **Client:** `rules/vision.ts` (`sees`, `visionRangeOf`, `visibleCells`) is pinned by `contracts/vision-cases.json`. `MapState.fogOfWar`. The grid's `litCells` (own characters; the GM's with 👁 Party vision, from all party combatants) feeds the canvas's fog wash (`map-render.ts`), the "Fogged — out of sight" legend row and "Out of sight" cell tooltips. The GM flow has a **Fog of war** checkbox (off by default), and the Quick Battle panel shows a 🌫 Fog badge.
- **Content:** the **Night Camp** map (30×22: a walled camp with two gates, hedges, tents, a rise) and the **Fog** preset (`fog: true`). The Skirmisher sees the Goblin Sentry through the north gate and the Bruiser sees the Goblin Scout at the west gate. The Lurker, the Archer and the Ogre start unseen.

## PR 2 — Per-viewer playback (3C.1)

### Rules

- `RoundSightings` (V6): `Build(startState, outcome)` → each combatant's cell at every moment (tick start, each movement step, Attack phase, end of round); `Seen(sources, combatantId, moment)`. Sources move too: they're looked up at the same moment.
- No change to `RoundResolver`. If rebuilding step positions from `MovementOutcome` paths turns out to be ambiguous (B2 back-ups, reactions stopping movers), add a small `TickOutcome.StepPositions` instead and note it here.

### Server

- `ResolutionViewFilter` (V7): full `ResolutionPayload` + `RoundSightings` + `ViewerScope` → a viewer's payload. Redacts movements (`PathSteps`), attacks / heals / conditions / ability uses / reactions (anonymous sides), watching and unused reactions (own side), queues, updated combatants, defeats, revives, end-of-round lists.
- `ResolutionFeedFormatter`: new lines for anonymous attackers and unseen targets (V7); existing strings byte-for-byte unchanged. The filter formats feed text after redacting.
- `RoundOrchestrator`: one `ResolutionCompleted` and one set of `CombatantDefeated` per viewer when fogged.
- GM encounters: "Fog of war" defaults to on.

### Client

- `playback-timeline.ts`: movement beats honour `PathSteps`: a token appears (fade in) at its first seen step and disappears (fade out) after its last, leaving a "last seen" ghost until the end of playback; an attack with a null attacker shows the edge flash and "⚔ -n from the fog"; null targets show "hit" / "miss" only.
- `ResolutionPlaybackService`: tokens that exist only for part of a round (positions, `hpOf` for enemies who appear mid-round).
- `round-lanes.ts`: enemy lanes only for ticks they were seen in; anonymous attacks in an ally's lane read "attacked from the fog".
- `feed-format.ts`: "an unseen enemy" styled like an enemy name.
- Builders: `pathSteps`, nullable sides.

### Content

Fog preset: one goblin archer placed to shoot from beyond the Bruiser's vision but inside the Scout's, so the two viewpoints differ in playback.

### Tests

- **Rules:** `RoundSightingsTests` (an enemy walking into and out of view; a viewer walking into view of a still enemy; a mover stopped by a reaction; B2 back-ups); scenario `expect.sightings`.
- **Api:** `ResolutionViewFilterTests`, one per V7 row; the GM payload equals today's (feed text pinned); a characterization case per new feed line.
- **Integration:** GM + player: an enemy crosses the player's view mid-round → the player's `ResolutionCompleted` has a partial `pathSteps`, the GM's has the full path; an attack from beyond the player's vision arrives with a null attacker; a prepared reaction's `watching` reaches only its own side.
- **Client:** playback-timeline appear / vanish beats and anonymous attacks; round-lanes partial enemy lanes.
- **E2E:** Fog preset, seeded: the archer's shot shows "An unseen enemy hits …" in the feed; the GM in `combat-loop.spec.ts` (fog on) sees its name.

**Done when:** in the Fog Quick Battle, an enemy walking across the edge of your sight appears and disappears mid-move, a shot from the fog damages you with an anonymous feed line, the GM's screen and feed show the full truth, and nothing in the player's WebSocket frames names an enemy they never saw (checked by the integration test).

### What changed in PR 2

Built as planned, with these differences:

- **No resolver change.** `RoundSightings` (Rules) rebuilds every moment's positions from the outcome: a mover stands on `Path[min(step, last)]` (a path index is its step); a reaction that drops someone sets their status at that step; attacks, heals and stabilizes change statuses from the next tick; the end of round comes from `outcome.Next`. **B2 back-ups are approximated** by the reported path (the backed-up cell is the path's end), which is what the client draws anyway. A source always sees itself; a fallen source sees with `Vision.RangeOf` its new status (adjacent only), the dead nothing.
- **Builder / filter split.** The mapping from the Rules outcome to the wire moved out of `ResolutionService` into `ResolutionPayloadBuilder`, which takes an optional `ResolutionViewFilter`. The GM's payload (and everyone's when fog is off) is `Build(null)`, the same code as before, so the characterization tests still pin the GM's feed byte for byte. Players' copies are built from the Rules outcome, not by editing the full payload, so feed text is formatted from the redacted data. `ResolveRoundAsync` returns a `ResolvedRound` (the full payload + `ResolutionViews`, which builds a viewer's copy on demand, working out the sightings once). `ViewerBroadcaster.ResolutionCompletedAsync` sends one copy and that copy's `CombatantDefeated`s per viewer when fogged; `Viewer` became public.
- **Wire changes** (all optional or nullable, so fog-off payloads are unchanged): `ResolutionPayload.Fogged` (a player's copy); `MovementResult.PathSteps` (the step of each kept path cell; null = every cell) and a nullable `FinalPosition` (null = walked out of sight); `TickResult.Sightings` (`SightingDto`: enemies that didn't move this tick but were seen at some steps, and whether after the movement); nullable ids and names on attacks, heals, reactions and conditions' sources; `QueuedActionDto.Tick` (an enemy's queue holds only the ticks it was seen in, tagged; its target cell dropped); `PlanningCombatantDto.Position` (so an enemy that came into view mid-round is placed at the next planning phase). A heal by an unseen healer has `AbilityId ""`.
- **Redaction rules as built (V7):** an enemy movement keeps the seen steps (steps after its path repeat its last cell) and its final cell only if seen at the Attack phase; `blockedByCombatantId` only if known. Attacks: both sides known → full; unknown attacker → anonymous (a wasted one is dropped), the roll keeps the d20, accuracy and the target-side dodge parts; unknown target → hit or miss only (damage, HP and dodge 0); neither → dropped. Parry / Intercept need the reactor known. Conditions need the target known (an unknown source → no source, wasted ones dropped). Effects need both sides; blocked actions the combatant known at the tick start; ability uses the caster. Watching and unused prepared reactions: own side only (V10). Updated combatants, periodic effects, expiries and bleedout: allies and enemies known at the end of the round. Defeats: known when they fell or at the end of the round.
- **Feed lines (V7):** "An unseen enemy hits Mira for 4 damage (HP: 12 → 8)" / "misses Mira" / "— goes down!" / "— defeated!" / "— finished off!"; "Kestrel's shot at an unseen enemy hits" (also "'s attack", "'s Twin Shot", and "fails — reason"); "Mira is healed for 6 (HP: …)"; "Mira's Mend heals someone out of sight"; an intercept by an unseen enemy names "an unseen enemy". A fogged movement reads "Goblin comes into sight at (4, 1)" or "Goblin moves out of sight". These are pinned in `ResolutionViewFilterTests` rather than the characterization tests (which pin the GM's text).
- **Fog of war defaults to on** in the GM flow. `combat-loop.spec.ts` and `enemy-ai.spec.ts` untick it (`gmSetFog`) to keep testing the shared board; a new combat-loop test plays with fog on.
- **Client:** `buildTimeline(…, fog)` takes a `FogView` (allies, who was on screen at the start) and, for a fogged copy, writes `visible` changes on the beats from `pathSteps` and `sightings` (`SightTracker`); an enemy the tick says nothing about goes out of sight. `ResolutionPlaybackService` keeps a `roster` (the board before the round + enemies in the end-of-round rows + stand-ins for enemies only seen mid-round) and `sightingOf(id)` ('shown' / 'ghost' / 'hidden'); the grid draws the roster during fogged playback, fades tokens in and leaves faded, dashed "last seen" ghosts (`ghost-token`) until playback ends. An attack from the fog flashes a dashed red `fog` aura with "⚔ -n from the fog"; a shot into the fog floats "🌫 hit" / "🌫 miss". The encounter store drops enemies a fogged copy no longer lists and adds new ones (`fromPlanningRow`); `MapState` places combatants from planning rows' `position`. `round-lanes.ts` uses `QueuedActionDto.tick` ("Out of sight" slots) and adds "🌫 Attacked from the fog" to the target's slot; `feed-format.ts` styles "an unseen enemy" / "someone out of sight" as an enemy. The grid's style budget went to 8 kB (warning) / 10 kB (error).
- **Content:** the Fog preset already had a Goblin Archer behind the camp wall; the new **Goblin Sniper** (0,14, vision 12, Twin Shot) is the one that differs: it sees the Bruiser through the west gate from beyond the Bruiser's 6 (pinned in `MapCatalogTests`). With seeded dice its shot reads "An unseen enemy misses Bruiser", and the Ogre "comes into sight at (15, 5)".
- **Tests:** `RoundSightingsTests` (9), scenarios `sightings-enemy-walks-into-view.json` / `sightings-viewer-walks-into-view.json` with the new `expect.seen` / `expect.sightings`; `ResolutionViewFilterTests` (14, incl. the prepared-reaction privacy check, which is a unit test rather than an integration one); `FogHubTests.Playback_is_filtered_per_viewer` (partial `pathSteps`, null final cell, the anonymous line, the GM's full path, and no raw frame naming the far goblin); client specs for the timeline, lanes, feed, store and map; E2E: the Fog shot (quick-battle and seeded-dice) and the GM / player fog test in `combat-loop.spec.ts`.
- **Not measured:** the performance check on Open Field with fog on (Risks & notes). Copies are built lazily, one per player, and sightings once per round.

---

## PR 3 — Information sharing (3C.2)

### Rules

- `ActionType.CallOut`, `RulesConfig.CallOutApCost = 1`; resolved in the Effects phase: the caller's sight at the Attack-phase moment → `TickOutcome.CallOuts` (`{ callerId, reported: [combatantId…] }`). Stunned blocks it.
- `PlanValidator`: Call Out only when the encounter allows it (a new `callOutAllowed` flag in its options; shared cases).
- `RulesConfig.IntelExpiryRounds = 3`.

### Server

- `Encounter.IntelSharing` (migration `AddIntelSharing`), Redis active encounter, GM toggle (`StartEncounter(…, intelSharing)`), preset `intel`.
- `ViewerScope`: in `shared` mode every party viewer's sources are the whole party; in `callout` mode, the viewer's own characters.
- `IRedisGameState`: `encounter:{encounterId}:intel` read / write; `ResolutionService` updates it after each round (S4 rules: last sighting, reports, removals, expiry).
- `PlanningService`: targets with intel from the last resolution count as known (S5).
- `PlanningPhaseStarted.Intel[]` per viewer; `ResolutionPayload.CallOuts[]` redacted (allies get the report; seen enemies get "shouts a warning").
- Feed: "Kestrel calls out: Goblin Archer at (14, 3), Ogre at (12, 6)", "Kestrel shouts a warning". GameEvent `call_out`.
- `apCosts` include `call_out` only in `callout` encounters.

### Client

- Action bar: **📣 Call Out** button (callout encounters only), queued like Defend.
- `MapState.intel`; ghost tokens for stale entries (dashed, faded, "Last seen round 3" / "Reported by Kestrel, round 3"), targetable when S5 allows (a "may have moved" warning on the action bar, like the line-of-sight warning).
- Playback: "📣" on the caller, and reported enemies' ghosts appear on allies' screens.
- `GmFlowComponent`: intel sharing radio buttons under "Fog of war".

### Content

No new Quick Battle (S8). `docs/smoke-test.md` gains a two-player callout walkthrough on the Fog map (GM picks Night Camp, fog on, callout).

### Tests

- **Rules:** scenarios `callout-reports-what-caller-sees.json`, `callout-stunned-blocked.json`; `PlanValidator` shared cases (Call Out refused in shared mode; costs 1 AP).
- **Api:** `ViewerScope` modes; intel update rules (seen → ghost, seen elsewhere / cell empty / dead → removed, expiry); planning against fresh intel accepted, against expired intel rejected.
- **Integration:** two players in a `callout` encounter: player A sees a goblin, player B doesn't; A calls out; B's next `PlanningPhaseStarted` has it in `intel`, and B's attack on it is accepted.
- **Client:** ghost rendering and targeting, Call Out button.
- **E2E:** a two-context spec (GM + two players or one player with the GM checking): call out and see the ghost on the other screen.

**Done when:** with `shared`, two players see the same enemies; with `callout`, each sees only their own, a Call Out puts the reported enemies on the ally's screen as ghosts that can be shot at next round, and ghosts fade from the map when they're stale.

### What changed in PR 3

Built as planned, with these differences:

- **Call Outs live on each tick.** `TickOutcome.CallOuts` (Rules) and `TickResult.CallOuts` (wire) instead of a top-level `ResolutionPayload.CallOuts[]`, so playback and the round timeline handle them with their tick. A Rules report is `CallOutOutcome(CallerId, Reported)` with a `ReportedEnemy(CombatantId, Position, Status)` per enemy (not just ids); the wire's `CallOutResult` adds the caller's name, the enemies' names and the feed line. Statuses are the ones from before the tick's attacks (`RoundContext.TickStartStatus`), positions after its movement. The caller's sight is its effective vision from where it stands after the movement; a caller dropped by that tick's attacks still reports what it saw. Dead enemies aren't reported.
- **Redaction:** an ally's Call Out is sent whole; an enemy's only to a viewer who knew the caller at that tick's Attack moment, with an empty report and "Kestrel shouts a warning"; otherwise it's dropped. The GM gets the full payload.
- **Who sees through whom.** In `shared` mode only users who control a party character get the whole party's sight; a connected user with no character still sees no enemies. `Viewer` gained an `IntelKey` (`party` / `user:{id}`), and `ViewerScope.IntelKeys` lists the keys to update after a round.
- **Ghost rules as built (`IntelTracker`, S4).** For each enemy, the latest news this round wins: the last moment one of the key's sources saw it, or an ally's Call Out (which comes after its tick's sightings; a sighting wins a tie). An enemy seen at the end of the round gets no ghost (it's on the board). The "its cell is seen empty" rule applies only to entries **not refreshed this round**: applied to fresh ones it would delete most ghosts the moment they're made (you usually watch an enemy leave a cell). An enemy last seen dead leaves no ghost. A ghost goes after `RulesConfig.IntelExpiryRounds` (3) rounds. An entry is targetable when it was gathered in the round just played (`IntelTracker.Targetable`). In `callout` mode a key only takes reports from allies outside its own sources.
- **Planning against intel (S5).** `PlanningService` adds fresh intel cells to the planner's known positions, accepts an attack at a ghost's id, and doesn't check whether that enemy is dead (that would leak it); resolution then checks range and sight from its real position. Older ghosts stay "Unknown target.". `PlanningViewFilter.Intel` leaves out enemies the viewer currently sees.
- **Wire:** `PlanningPhaseStartedPayload.Intel` (`IntelDto`: id, name, cell, round, tick, source, reporter, `targetable`; null for the GM and with fog off). `EncounterStartedPayload.IntelSharing` (since PR 1) is now real. `StartEncounter(joinCode, mapId, fogOfWar, intelSharing)`: SignalR hub methods can't have optional parameters, so every caller sends all four (`null` = `shared`). With fog off the server stores `shared` whatever was sent; a preset's `"intel": "callout"` needs `"fog": true` (`BattlePresetCatalog` stops the API otherwise). GameEvent `call_out` (caller and reported enemies).
- **Client:** intel lives on `EncounterState.intel` (from each `PlanningPhaseStarted`), not `MapState`; `EncounterState.callOutAllowed` / `callOutAllowed(costs)` read whether the round's AP costs list `call_out`. Ghosts are red, dashed, faded tokens with a 📣 (reported) or ? (seen) badge, paler when too old to target; clicking a targetable one queues a melee attack if the queued moves end next to it, else a ranged attack, and the action bar warns "🌫 Goblin was reported at (12, 8): it may have moved". **Reported enemies show at the next planning phase, not mid-playback:** playback shows 📣 over the caller and the feed line (in the tick's effects beat), and the round timeline a 📣 slot with the report. `validatePlan` refuses a Call Out with "Call Out isn't used in this encounter." unless the costs list it. The GM flow's radio buttons ("Shared sight" / "📣 Call Out") show only with fog on.
- **Tests:** Rules: `CallOutTests` (5), scenarios `callout-reports-what-caller-sees.json` / `callout-stunned-blocked.json` with a new `calls out` event-log line, three shared plan-validation cases (`callOutAllowed`). Api: `IntelTrackerTests` (9), `ViewerScopeTests` for both modes, `ResolutionViewFilterTests` (+3: ally report, enemy's warning, unseen caller dropped), `PlanningServiceTests` (+5: fresh intel accepted, stale rejected, Call Out allowed / refused), `BattlePresetCatalogTests` (`intel`). Integration: `IntelHubTests` (shared: the blind player sees what the seer sees; callout: the blind player doesn't, gets the report in `intel` after a Call Out and its attack on it is accepted; on the new `it-callout` map) and an intel round trip in `RedisCombatantStateTests`. Client: store, grid (button, ghosts, targeting, warning), timeline, lanes, GM flow and hub specs. E2E: `combat-loop.spec.ts` "Call Out" (GM + two players, on the blank map so it works for any random profile).
- **Content:** no new Quick Battle (S8); the smoke test has a three-window walkthrough on Night Camp.

---

## PR 4 — Hidden enemies & ambush (3C.3)

### Rules

- `CombatantState.Hidden`; `CombatProfile.Perception` (default 0).
- `RoundResolver`:
  - targeting: `CheckAttackTarget` / heal / condition twins → `WastedReason.TargetHidden` for an enemy target that's Hidden (H5); `FindAutoTargets`, opportunity attacks, movement triggers and Intercept skip Hidden enemies.
  - revealing (H4): an attack or enemy-targeting ability by a Hidden combatant clears Hidden when it resolves, after adding `RulesConfig.AmbushAccuracy` (+2) to its roll (`AttackRoll.AmbushAccuracy`), and the target's attack triggers ignore it (H6). A prepared reaction firing reveals.
  - `hide` effect (Effects phase): wasted `seen` if a standing enemy sees the user; else Hidden.
  - spotting (H3) at the end of each tick: `TickOutcome.Spotted`. `RulesConfig.SpotDifficulty = 15`.
  - `RoundOutcome.Next` carries `Hidden`.
- `Vision.SeenBy` skips Hidden enemies (so filtering and Call Out never reveal them).
- `EnemyAi` (H8): ignore Hidden enemies; a Hidden AI combatant holds until it can attack this round; Hide when it's ready and unseen.

### Server

- Redis `encounter:{encounterId}:hidden`; `EncounterStateLoader` loads it; `ResolutionService` writes it.
- `abilities.json` / `AbilityCatalog`: effect kind `hide` (self-target only); `hide` ability. Profiles: `perception`; preset overrides `perception`, `hidden`. Migration `AddHiding` (the profile's `Perception` and the `hide` effect in the snapshot).
- `AddMonster(…, hidden)`; staged monster JSON `hidden`.
- Filters: a Hidden enemy is never in a party viewer's payload until spotted or revealed; its own side gets `isHidden` on its rows.
- Feed: "Kestrel spots Goblin 3!", "Goblin 3 springs from hiding!", "Kestrel hides", "Kestrel can't hide — Goblin 2 sees her", "(+2 ambush)" after the target's name. GameEvents `spotted`, `revealed`, `hidden`.

### Hub contracts

| Record | Change |
|---|---|
| `PlanningCombatantDto` / `CombatantDto` | + `IsHidden` (own side and GM only) |
| `TickResult` | + `Spotted[]` (`{ hiddenId, hiddenName, spotterId, spotterName, roll?, automatic, feedText }`) |
| attack `roll` | + `AmbushAccuracy` |
| `AddMonster` | + `hidden` parameter |

### Client

- Own Hidden tokens translucent, "Hidden" chip (`ConditionChipsComponent` styles it like a condition, but it's its own field).
- Playback: "❗ SPOTTED" fade-in, "AMBUSH!" on a revealing attack; the timeline shows "(+2 ambush)".
- `GmFlowComponent`: "Hidden" checkbox when adding a monster; GM sees Hidden enemies translucent.
- Ability bar: Hide's tooltip says it fails if an enemy sees you, and the action bar warns when one does (from the planner's view).

### Content

- `hide` ability (Scout; a new **Goblin Lurker** override in presets: Grunt with Hide and `hidden`).
- Rework **Ambush** (`"fog": true`, on a new **`woods.json`** map with thickets): goblins start Hidden in the thickets along the path; the party walks in. A second preset, **Lurkers**, lets the party ambush: the Scout starts Hidden near an AI patrol.

### Tests

- **Rules:** scenarios `hidden-not-targetable.json`, `hidden-ignores-auto-and-reactions.json`, `spot-adjacent-automatic.json`, `spot-roll-succeeds.json` / `spot-roll-fails.json`, `spot-no-dice-without-candidates.json`, `reveal-on-attack-ambush-bonus.json`, `reveal-parry-doesnt-fire.json`, `hide-fails-when-seen.json`, `hide-then-target-wasted.json`, `hidden-blocks-path-then-spotted.json`, `ai-hidden-holds-then-ambushes.json`, `ai-ignores-hidden-hero.json`.
- **Api:** catalog validation (`hide` effect, `perception`, `hidden`), filter cases (a Hidden enemy inside a player's vision isn't sent), characterization for new lines.
- **Integration:** GM adds a Hidden monster next to the player's path; the player's payloads omit it until the round it's spotted; `Spotted` arrives with it.
- **Client:** hidden token style, spotted / ambush cues.
- **E2E:** Ambush (seeded): walk into the woods, see "springs from hiding" and "(+2 ambush)".

**Done when:** in Ambush, goblins hidden in the thickets don't appear even inside the party's vision until spotted or they strike (with +2 to hit), the Scout spots them sometimes with a roll and always when adjacent, Hide works only out of sight, the AI waits in hiding and then pounces, and the GM sees the hidden ones throughout.

### What changed in PR 4

Built as planned, with these differences:

- **Hidden needs fog.** A preset's `"hidden": true` needs `"fog": true` (`BattlePresetCatalog` stops the API otherwise), and the GM's `AddMonster(…, hidden)` only makes a monster Hidden in a fogged encounter (with fog off every player is sent everything anyway). A monster staged Hidden in the lobby is announced (`MonsterAdded`) to the GM only.
- **Spotting order (H3).** At the end of each tick, for each Hidden combatant in combatant order: an **adjacent** standing enemy that sees it spots it automatically (checked first, no dice); otherwise each standing enemy that sees it rolls d20 + Perception ≥ 15, in combatant order, until one succeeds. No candidate, no dice. Failed rolls are kept in the Rules outcome (`TickOutcome.SpotChecks`, event-log lines "t1 H fails to spot G: 14 < 15") but not sent to clients; `TickOutcome.Spotted` is the successful ones. A spot clears Hidden for the whole side from the next tick.
- **Reveals carry a step.** `TickOutcome.Revealed` (`RevealOutcome(CombatantId, Step)`): a prepared reaction that fires from hiding at a movement step reveals at that step (from 1); attacks and conditions on enemies reveal at step 0 (the Attack / Effects phase). `RoundSightings` applies a reveal to that step's frame, step 0 to the Attack frame. A condition landing on an enemy reveals its caster too; a wasted attack reveals nothing. Hidden Hide attempts are reported in `TickOutcome.Hides` (`HideOutcome(CombatantId, AbilityId, SeenById)`).
- **Falling clears Hidden** (like conditions), and the Hidden set only holds standing combatants.
- **The AI hold rule (H8)** reads "strikes before walking": a Hidden AI's plan stands only if it attacks (or Charges) before any Move or Disengage, else it's emptied. A melee goblin that walks up would be spotted (adjacent) at the end of that tick before it could strike, so walking-then-striking isn't allowed from hiding. When anyone is Hidden, each AI team plans on its own view of the state (enemies Hidden from it dropped). `ChooseHide`: one that isn't Hidden, has Hide ready, and is seen by no enemy it knows of plans `[Hide]` alone.
- **Pathing (H5).** A mover's path treats enemies Hidden from it as empty cells, so it walks into them and is blocked there (B1); now adjacent, it spots them at the end of the tick.
- **Migration** `AddHiding` (the profile's `Perception`; the `hide` effect lives in the abilities JSON already), not `AddPerception` (H7 and H10 named it both ways).
- **Wire:** `CombatantDto` / `PlanningCombatantDto` `IsHidden` (and `Perception`); `TickResult` gained `Hides[]` (`HideResult`: who, success, who saw them if the viewer knows), `Revealed[]` (`RevealedResult`: who, step) and `Spotted[]` (`SpottedResult`: hidden, spotter, roll, perception, automatic; null lists when empty); `AttackRollDto.AmbushAccuracy`; wasted reasons `target_hidden` and `seen`. A viewer gets a Hide only if they saw the hider, a reveal if they see the combatant at that moment, a spot if they know the spotter (its side) or the Hidden one (its side: "Kestrel has been spotted!" when the spotter is unseen). GameEvents `hidden`, `hide_failed`, `revealed`, `spotted`.
- **Feed:** "Kestrel hides", "Kestrel can't hide — Goblin is watching" ("someone is watching" for an enemy the viewer doesn't see), "Goblin springs from hiding!", "Kestrel spots Goblin! (d20 12 + 3 = 15)" / "(right next to it)", "(+2 ambush)" after the target's name (after any "(+2 high ground)").
- **Client:** Hidden is a derived chip ("🫥 Hidden", dashed grey, `rules/hiding.ts`) appended by `ResolutionPlaybackService.conditionsOf` like Channeling, and Hidden tokens are translucent (`hiddenOf`, a `hidden` cue on beats). Playback: "🫥 HIDDEN" / "seen" in the effects beat, "AMBUSH!" where a reveal happens, and a new `spotted` beat after the effects ("❗ SPOTTED"; in a fogged copy the spotted enemy comes into sight). The round banner says "Spotting". The Hide button's tooltip explains Hidden and warns "⚠ Goblin can see you there — Hide will fail" for known enemies that would see where the queue ends. GM flow: a 🫥 Hidden checkbox and a badge on staged monsters.
- **Content:** the Woods map (a path between two thicket hedges with gaps, clearings behind); **Ambush** reworked on it (two goblins in the open, a Goblin Skulker with Hide, Hidden goblin archers in two clearings, a Hidden ogre waiting to Charge); **Lurkers** (order 16): the party's Scout starts Hidden by a hedge gap as an AI patrol comes down the path. No separate "Goblin Lurker" override: the Skulker is the Grunt with Hide.
- **Tests:** Rules: 14 scenarios (the planned `hidden-ignores-auto-and-reactions` split into `hidden-ignores-reactions` and `hidden-skipped-by-auto-targets`), `VisionTests` (Hidden skipped by `SeenBy`). Api: catalog tests (Hide, Perception, `hidden` needs fog), shipped profiles' Perception, the hiding presets start their lurkers out of the other side's sight. Integration: the Hidden set's Redis round trip; a GM-staged Hidden monster 4 cells from the player is sent only to the GM, and planning at it is "Unknown target.". Client: timeline (hide, reveal at a step and in the Attack phase, spotted with and without a known spotter), playback service (chip until the reveal plays), lanes "(+2 ambush)", ability bar warning, `rules/hiding.ts`. E2E: Lurkers (translucent Scout, Hidden chip, still hidden after a round) and Ambush (the Hidden goblins aren't on screen). The seeded "springs from hiding" E2E wasn't added: it takes several rounds of walking and depends on the AI's path, so the resolver's scenarios and the timeline specs cover it instead.

---

## Not in this phase

- **The AI respecting fog** (targets only what its side sees, investigates last known positions) → 3D.1. 3C only teaches it about Hidden (H8).
- **Hidden traps and hazards** seen only by high-Perception characters (`GAME_DESIGN.md`) → 3D.4, with hazard cells.
- **Vision conditions and abilities:** Keen Eye (+vision, reveal), Smoke (conceal allies), Blinded, Dazzled reducing vision. The `vision` modifier and Concealed / Revealed conditions (`ABILITIES.md`) come with the first ability that needs them.
- **Light and darkness** (torches, night maps cutting vision). A map-level vision cap would be the cheap version.
- **Proximity auto-share** as a third `intelSharing` mode (S1).
- **Hiding allies from each other** (V1).
- **AoE into fog** and friendly fire from imperfect information → 4.1.
- **GM reveal / hide mid-fight** → 4.3 (GM overrides).
- **Reconnect / resync** of a fogged view after a page reload → Phase 5 (there's no resync for any state yet; when it comes, it goes through the same filters).
- **Revealing the whole battlefield when the encounter ends.** Nice to have; add to `EncounterEnded` if cheap.

---

## Docs to update

At the end of each PR, as the feature lands:

- `CLAUDE.md`: Current Status; Rules description (`Vision`, `RoundSightings`, Hidden, spotting, Call Out); profile and preset fields (`visionRange` / `vision`, `perception`, `hidden`, `fog`, `intel`); hub methods (`StartEncounter`, `AddMonster`) and payload fields; the per-viewer groups under Real-Time; Redis keys (`intel`, `hidden`); Quick Battle presets (Fog, Ambush, Lurkers); migrations count; Documentation list (add this doc); Shared Contracts (`vision-cases.json`).
- `ROADMAP_STRATEGIC.md`: Phase 3C status blocks; Redis changes by slice (the `visibility:` key dropped, `intel` and `hidden` as built); Database changes by slice (fog and intel settings); Combat Profile Values (`VisionRange`, `Perception`; `ShareRange` not needed); hub table (`VisibilityUpdated` not needed: per-viewer payloads instead); Open Design Decisions "Info sharing model" → Design Decisions Log.
- `ELEVATION.md` §6 / open questions: high ground and vision (V2).
- `LEY_LINES.md` L17: enemies' affinities visible only while you see them (V10).
- `ABILITIES.md` "Perception and concealment": what was built, what's still later.
- `SPRINT_3B6.md` "Not in this slice": enemy prepared reactions hidden (V10).
- `GAME_DESIGN.md`: allies always visible (V1); the two sharing modes.
- `Scenarios/README.md`: new fields, `expect.seen` / `expect.sightings`, spotting dice order, event-log lines.
- `docs/smoke-test.md`: fog (two browsers), callout, ambush steps.

---

## Risks & notes

- **Leaks are the failure mode.** Anything sent to the group today is a candidate: names in feed text, `PlayerLockedIn`, ids in `Queues`, `UpdatedCombatants`, roll breakdowns, ability cooldowns. The integration test in PR 2 should scan the player's raw frames (the `HubClient` already records them as JSON) for the unseen monster's id and name, not just check fields we thought of.
- **Two payload paths.** Fog-off keeps the old single send; fog-on builds per-viewer payloads. Keep them one code path where possible (the GM's filtered payload *is* the full payload), so the characterization tests keep covering the logic players get.
- **Playback with gaps** is new for `playback-timeline.ts` and `ResolutionPlaybackService`: tokens that exist for part of a round, HP for someone first seen mid-round, a token removed while a camera follows it (`focusCells`). Expect most of PR 2's client time here.
- **Client and server must agree on fog.** If the client fogs a cell the server considers seen, an enemy token stands in the dark; the other way round, an empty lit cell might hold an unseen enemy. The shared fixtures and one `Vision.Sees` are the guard; add a dev-mode assertion that every received enemy stands on a cell the client thinks is visible (GM excepted, Hidden excepted).
- **Planning against your view changes which plans are valid.** A path the client previews around known enemies may be blocked by an unseen one. That's intended (V9), but expect "why did I stop?" in playtests; the feed's "blocked by …" line should name the now-visible blocker.
- **AI omniscience** may feel unfair in fog-heavy maps (V13). If playtests say so, pull the 3D.1 part ("target only what its side sees") forward; `Vision.SeenBy` is already the function it needs.
- **Performance:** one payload per player per round, plus sightings for every moment. Small for 2–6 players and ≤ 60×60 maps; measure on Open Field with fog on before PR 2 merges.
- **Seeded E2E:** new presets only. Spotting dice (PR 4) are rolled only when there's a Hidden combatant and a candidate spotter, so existing seeded runs don't shift.
- **Quick Battle and 3C.2.** One user sees all their characters, so `callout` can't be tried alone (S8). Budget time for two-browser testing.
