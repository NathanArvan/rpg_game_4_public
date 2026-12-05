# Smoke Test

How to check that the client ↔ SignalR ↔ API ↔ Redis/Postgres loop still works after a change.

## Fastest manual check — Quick Battle

Log in (⚡ Quick Register), pick a preset in the **⚡ Quick Battle** box and press **Start Quick Battle**. You control the whole party against AI enemies; no session, join code or characters needed. Click one of your tokens (or its tracker row) to choose who you're planning for, then **Lock In All**. The Quick Battle panel has Force Resolve, Restart and Leave. **Training Dummy** ends on the first hit, which makes it the quickest way to see a full battle through to the result screen. Presets live in `server/src/RpgGame.Api/QuickBattle/Presets/`.

**Abilities** (3B.3): the Bruiser starts next to a goblin. Click **Power Strike** in the action bar (the grid shows its reach and outlines legal targets), click the goblin, lock in. The feed reads "Bruiser's Power Strike hits …", the name floats over the Bruiser during playback, and next round the button shows ⏳ 2 and is disabled (the tracker shows the cooldown too). The Ogre uses Power Strike on you when it's ready. Esc cancels an armed ability. **Cleave** (Bruiser) shows its area and a **Use Cleave** button; it hits every enemy next to the Bruiser when it resolves, one roll each. **Twin Shot** (Scout) takes up to two picked enemies (numbered rings, **Done (1/2)** to fire at one). **Mend** (Skirmisher): with it armed, click the hurt Scout (starts on 5 HP) or yourself; playback shows a green +n, and a Downed hero healed with Mend gets back up ("UP") and plans again next round. The goblin Shaman mends its hurt allies. **Dash** (Scout, Skirmisher): walk your whole range, then arm Dash; the amber cells (up to 3 more, on top of your movement) are where it can go; click one, then shoot. **Charge** (Skirmisher): arm it and hover an enemy up to 6 cells away to see the expected run; click it, and in playback the Skirmisher runs next to it and strikes in the same tick ("+3 from moving" if it ran 2+ cells). The Ogre charges a hero in round 1.

**Conditions** (3B.4): click the Scout and arm **Mark**; its tooltip says what it applies ("Applies Marked … until end of next round"). Click Goblin 1, Lock In All. The two heroes who weren't planned defend, so the feed opens with "Bruiser is Guarded until the end of the round" (blue dot over the token). In the effects step Goblin 1 gets a purple aura with "Marked" and "Exposed" floating over it, the tracker row gets chips ("Marked · next round"), and a later hit on it reads "(+2 from conditions)". Next round the chips read "this round" and Guarded is gone; after that round they expire ("Goblin 1 is no longer Marked"). **Battle Cry** (Bruiser) gives itself and allies within 3 cells Emboldened (+2 damage); **Stoneskin** (Skirmisher) halves damage it takes from the next tick on. The goblin Shaman shouts Battle Cry. The round timeline's tick details show which part of a roll came from conditions. **Ongoing damage** (3B.4 PR 2): the Scout's **Firebolt** sets its target Burning on a hit; at the end of that round (and the next) an orange "🔥-n" floats over it, the HP drops and the feed reads "Ogre takes 4 damage from Burning (HP: 19 → 15)", before any bleedout lines. Goblin 2 opens with **Envenom** (Poisoned: 2 damage at the end of each of three rounds, "☠-2"). The Ogre (a Brute) sometimes shrugs off a harmful condition: "RESISTED" floats over it and the feed says "Ogre resists Burning". A burn that drops someone shows DOWN / fades them at the end of the round, and can end the fight.

**Crowd Control** (3B.4 PR 3): Goblin 2's **Hamstring** Slows the Bruiser in round 1; next round its action bar shows "🦶 2 (-2 Slowed)" and the move highlight is two cells shorter. The Bruiser's **Shield Bash** on the goblin next to it (early in the queue) stuns it: "Goblin 1 is Stunned until the end of the round", then in the next tick "⛔ STUNNED" floats over it, the feed says "Goblin 1 is Stunned and can't act" and the round timeline strikes the cell through. The Shaman's **Sap** Weakens: next round "AP 0/3 (-1 Weakened)". The Scout's **Entangle** Roots a goblin (it attacks if it's in reach, otherwise defends; a Rooted hero's move highlight is hidden and Dash / Charge are disabled). The Shaman's **Hex** stuns a hero into the next round: that hero's action bar reads "⛔ … — Stunned, skips this round", Lock In All counts it as planned, and if no one else can act the round plays out by itself. The Skirmisher's **Haste** gives an ally +2 movement and +1 AP next round.

**Reactions** (3B.6 PR 1): every hero starts next to one enemy. The move highlight hatches red the cells whose path steps out of an enemy's reach; hovering one says "Provokes an opportunity attack from Brute". Move the Bruiser away from the Brute and lock in: as the token takes its first step, an orange lunge and "OPPORTUNITY" show on the Brute, "⚔ -n" (or MISS) over the Bruiser, and the feed reads "Brute's opportunity attack on Bruiser hits for …". Then press **🏃 Disengage** (2 AP; the hatching goes away) and click a cell: the queue shows "Disengage to (x, y)", the feed says "… disengages to …", and no opportunity attack follows. A hero dropped mid-move stops on that cell with DOWN ("… falls at (x, y)"). The round timeline marks a move that drew a hit with ⚔. Walking up to an enemy, or circling one while staying next to it, never provokes. The Training Dummy never strikes back.

**Prepared reactions** (3B.6 PR 2, same **Reactions** battle): the Bruiser's **👁 Brace** and the Scout's **👁 Overwatch** buttons are blue, and their tooltip names the trigger ("Reacts when an enemy steps into reach"). Clicking one queues it straight away (no target); the action bar then says "👁 Watching (Brace): nothing can follow a prepared reaction", other abilities, Defend and Disengage grey out and grid clicks do nothing until you undo it. Queue Brace for the Bruiser and Overwatch for the Scout and lock in: the feed says "Bruiser prepares Brace" / "Scout prepares Overwatch" at tick 1, a 👁 badge sits on both tokens during playback, the Goblin Archer walking in from the top right draws "⚡ OVERWATCH" and "Scout's Overwatch hits / misses Goblin Archer", and the end of round reads "Bruiser's Brace goes unused" (nobody stepped into his reach). The round timeline shows 👁 on the reaction's tick, a faint bar after it, and ⚡ where it fired. Next round both are on cooldown (⏳ 1), used or not. The Archer itself takes up Overwatch with its last AP (its "goes unused" line if nobody moves near it in tick 2).

**Attack triggers** (3B.6 PR 3, same **Reactions** battle): queue **👁 Intercept** for the Bruiser (tooltip "Reacts when an ally within 1 cell is attacked"), and move the Skirmisher one cell left to (10, 10), next to him. Lock in: the feed says "Bruiser intercepts Goblin 1's attack on Skirmisher" before the attack lines, "⚡ INTERCEPT" floats over the Bruiser, and the goblin's swing ("Goblin 1 strikes Bruiser …") lands on him. The Skirmisher's **👁 Parry** (1 AP) after her other actions gives "Skirmisher parries (+4 Dodge)" and a blue shield the first time a goblin swings at her; the round timeline's details show "vs dodge 16 (+4 Parry)". The Brute spends its last AP on Parry ("Brute prepares Parry").

**Camera** (3M.1, **Open Field** battle, 48×32): it opens at 100% on the party in the top-left corner. Drag the map to pan (a short click still plans a move), middle-drag, arrow keys / WASD or the edge arrows; the wheel zooms around the pointer, + / − in the toolbar above the map (40%–200%). **Fit** shows the whole map; **◎** or **C** centres on the character you're planning for, and clicking a tracker row centres on a combatant whose token is off screen. Lock in: during playback the camera eases to follow the raiders walking in from the far corner; pan during playback and it stops following until next round; **🎥** turns follow off for good (remembered after a reload). A 20×20 battle (e.g. Skirmish) still opens with the whole map in view.

**Walls & paths** (3M.2, **Farmstead** battle, 24×20): walls are drawn as dark blocks and their cells take no clicks. Plan for the Scout (16,17): the green move range bends round the shed (cells behind it that are close in a straight line but far by path aren't green), and hovering a green cell draws a dotted line along the path the server will walk (dashed and labelled a forecast once something is already queued). Lock in: the token walks that path. The goblins come out of the house through its doorways, not into the walls. As GM, pick **Farmstead** in the map dropdown before **Start Encounter**: players start on the south edge, monsters in the house and barn.

**Ley points** (3M PR 4, **Ley Points** battle on the Wellspring, 24×18): the map glows where ley energy surfaces: the heart (pale gold) in the middle, the forge (orange) top right, the grove (green) bottom left with the blue stream through it. Hover the heart: "Heart — raw ley energy, power 3", and what the selected character would get there. Plan for the Bruiser (on the heart): the action bar reads "⚡ Channeling Heart (Ravager): +3 melee damage" and the tracker shows a gold ⚡ Channeling chip. Melee the Thrall next to it and lock in: the feed reads "Bruiser strikes Thrall for N damage (+3 channeling)". Plan for the Skirmisher in the grove: Mend's tooltip says it would leave Regenerating there; Ley Burst is enabled (it's disabled once a queued move leaves the grove). Move the Bruiser off the heart during playback and the chip goes away as the token steps off. The goblin Shaman walks onto the forge in round 1.

**Terrain** (3M PR 5, **Marsh** battle, 28×20): water is blue with ripples, rough banks dotted, thickets hatched green, the deep pool dark blue with a plank bridge. Plan for the Bruiser on the west shore: the action bar reads "🦶 4 movement left", the move highlight reaches only two cells into the water but four along dry ground, and hovering a water cell says "Shallow water — costs 2". Toolbar **Legend** lists the map's terrain. Queue a move into the water: "🦶 0 movement left". The goblins come round the pool by the bridge or the dry bank rather than wading; the archer behind the thickets can't be seen from the south. Once someone falls, others can step over the body (it costs 1 more) but never stop on it.

**Line of sight** (3M PR 3, **Ruins** battle, 28×18): plan for the Scout (14,15). The Lookout (14,11) is behind a pillar: its token is greyed and its tooltip says "No line of sight from (14, 15)"; so are the goblins behind the colonnade. Click it anyway: the attack is queued and the action bar warns "No line of sight from (14, 15) right now". Undo, move the Scout one cell sideways and the Lookout is no longer greyed. Lock in with the shot still queued from (14,15): the feed reads "Scout's attack on Lookout fails — no line of sight". The goblin archers only shoot at someone they can see, stepping out from behind the colonnade first.

## Automated (preferred) — Playwright E2E

`e2e/tests/quick-battle.spec.ts` is the quickest end-to-end check (one browser, a whole battle to victory, three-character planning, bleedout and Stabilize, an ability with its cooldown, Cleave + Mend, and Dash then shoot). `e2e/tests/enemy-ai.spec.ts` covers an AI monster. `e2e/tests/combat-loop.spec.ts` plays a real session with two isolated browser contexts (GM + player). It runs in CI on every PR (`e2e` job in `.github/workflows/ci.yml`) and takes ~10 seconds locally.

```bash
docker compose up -d --build          # anything serving the app on :4200 works
cd e2e
npm ci
npx playwright install chromium       # first time only
npm test                              # headless
npm run test:headed                   # watch both browsers drive the game
npm run test:ui                       # Playwright UI mode: step through, time-travel the DOM
```

Set `E2E_BASE_URL` to target something other than `http://localhost:4200` (for example the Angular dev server when the API runs on the host).

**Seeded dice.** `e2e/tests/seeded-dice.spec.ts` asserts exact rolls, so the API must run with `Dice:Seed=1`. `docker-compose.override.yml` (local `docker compose up`) and `docker-compose.e2e.yml` (CI: `docker compose -f docker-compose.yml -f docker-compose.e2e.yml up`) set it. For an API run on the host, set `Dice__Seed=1` (with `ASPNETCORE_ENVIRONMENT=Development`). The API refuses to start with a seed outside the Development and E2E environments.

**What it covers**

| Step | Asserts |
|---|---|
| GM quick-registers → creates campaign → starts session → connects → adds "Goblin" | REST auth/campaign/session endpoints, `JoinSession`, `AddMonster` staging |
| Player quick-registers → quick-creates a character → joins with the code | Character CRUD, `JoinSession`, `PlayerPresenceChanged` reaches the GM |
| GM starts encounter | `EncounterStarted` + `PlanningPhaseStarted` on both screens; player at (0,0), monster at (0,19) |
| Round 1: player plans a move to (3,3), locks in; GM locks in enemies | `PlanAction`, `LockIn`, `PlayerLockedIn` shown to GM, `LockInEnemies` triggers resolution |
| Resolution | `ResolutionCompleted` feed entry + token at (3,3) on **both** screens, round 2 planning begins |
| Round 2: player plans a ranged attack on the Goblin | Attack line appears in both feeds (hit/miss is random, so only the line is asserted), round 3 begins |

On failure, Playwright keeps a trace, screenshots, and video in `e2e/test-results/`; open the trace with `npx playwright show-trace <path>/trace.zip`. In CI they are uploaded as the `playwright-report` artifact along with container logs.

**Extending it:** helpers live in `e2e/tests/support/actors.ts` (`newActor`, `gmOpenSession`, `playerJoinSession`, `cell(page, x, y)`, `tokenAt`, …). Grid cells carry `data-x` / `data-y` attributes for targeting. Add a new spec per slice (e.g. `ap-budget.spec.ts` for 3B.2) rather than growing one giant test.

## Manual — when you want to eyeball it

1. `docker compose up --build`, open `http://localhost:4200` in two windows (one normal, one private so they don't share `sessionStorage`).
2. **Window A (GM):** ⚡ Quick Register → **GM** tab → name a campaign → Create Campaign → Start Session → note the join code → Connect to Session → add a monster.
3. **Window B (player):** ⚡ Quick Register → My Characters → ⚡ Quick Create Random → Back to Lobby → enter join code + display name, pick the character → Join Session. Window A should list the player under Connected Players.
4. **A:** Start Encounter. Both windows switch to the combat layout showing "Planning — Round 1".
5. **B:** click a green in-range cell (move) or the monster token (attack) → Lock In. **A** sees the ✓ in the tracker → Lock In Enemies (or ⚡ Force Resolve).
6. Both windows animate the resolution, add a "Round 1 Resolution" block to the Combat Log, and move on to Round 2.

For UI-only work with no server at all, use `http://localhost:4200/preview` (`EncounterPreviewComponent`), which seeds mock state and lets you toggle GM/player and planning/resolving.

## Known gaps

- Encounters never end: `EncounterEnded` is not broadcast yet, so rounds continue after one side is wiped out.
- The planning timer is 300s (`GameConstants.PlanningTimerSeconds`); timer-expiry resolution is not covered by E2E.
