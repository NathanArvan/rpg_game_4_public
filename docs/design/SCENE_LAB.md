# Scene Lab — reviewing how battles look

The Scene Lab (`/lab`) is where we review and change how the battle **looks and reads**: the map, the tokens, the
playback cues and the combat log. It shows hand-written **scenes** on the real combat layout (the same components a
real encounter uses, fed through the same NGXS actions the hub dispatches), so what you review is what players get.
It needs no server: `npm start` in `client/` and open `http://localhost:4200/lab`.

We use it instead of Figma or Storybook (decided 2026-12-12):

- What we review is the board, the feed and the round's playback working together. Storybook is good at showing one
  component on its own. Here it would mean faking every provider just to see the board.
- A scene runs the real code, so it can't drift out of date. When a contract changes, the scenes fail to compile, just
  like the test builders.
- An agent can write a scene, add a visual variant and take screenshots of it in one go. It can't do that with a Figma frame.

## The page

| Area | What it does |
|---|---|
| **Toolbar** | Scene title · **Player / GM** view · **⏮ Play round** (from the start) · **▶ / ⏸** (pauses *after* the current beat) · **⏭ Step** (one beat on; from the start if the round isn't playing) · **🔁 Loop** (replays the round when it ends) · speed **0.25× 0.5× 1× 2×** · **Reset** (back to the board before the round) |
| **Scene list** | Grouped by kind: still scenes, single events, full rounds; then **Captured** (this browser): rounds pasted from **📋 Copy round**, each with ⧉ (copy as a `.scene.ts` module, to keep it) and ✕ (remove); **＋ Captured round** opens a box to paste one into |
| **Notes** | The scene's summary and its **Look for** list: what this scene is for, and what to judge it on |
| **Follow one** | Pick a combatant to focus on: every other token and every log line that doesn't name them are dimmed. While a beat involves them, the others in that beat (their target, their attacker) stay lit |
| **Looks** | One row per UX area (see Variants below): a dropdown to draw the board in another variant, and **⇆ Compare** to see every variant side by side. While comparing, it suggests scenes that show the area well, and **🔗 Link cameras** (on by default) makes panning or zooming one pane move them all |
| **Beats** | Every playback beat of the scene's round, labelled "Tick 2 · Attacks" with what happens in it. Click one to replay the round straight to it (earlier beats are applied at once) and hold there, paused. Then you can Step or ▶ on from there |
| **Board** | The real `CombatLayoutComponent`: tracker, round timeline, round banner, map viewport, action bar, combat log |

### Everything is in the URL

```
/lab?scene=<id>&view=player|gm&beat=<n>&speed=<x>&variant=<area>:<variant>,…&compare=<area>&focus=<combatantId>&timing=<name>:<ms>,…
```

- `scene`: a scene id. An unknown or missing id opens the first scene.
- `view=gm` / `view=player`: whose eyes. Left out: the scene's `defaultView` (player unless it says otherwise; a round
  the GM captured opens as the GM).
- `beat=<n>`: replay to beat *n* (0-based, as numbered in the beat list) and hold there, paused.
- `speed`: 0.25, 0.5, 1 or 2.
- `variant=elevation:plain`: draw an area in a variant other than its default. Separate several with commas. Unknown
  areas or variants are ignored.
- `compare=elevation`: compare mode for that area (see below).
- `focus=<combatantId>`: follow one combatant (dims the rest). Ignored if they're not in the scene.
- `timing=framePauseMs:800,pathPreviewMs:1000`: try other pause and animation lengths (any `PLAYBACK_TIMING` name, whole
  ms up to 10000; `timing-param.ts`). The defaults live in `contracts/playback-timing.json` and `PLAYBACK_TIMING`, which
  must change together (the server waits out playback with them). Try a timing here before changing the defaults.

That means you can link to the exact moment something looks wrong ("`/lab?scene=preview-field&beat=4`"). An agent or a
Playwright script can open the same view. `/preview` (the old sandbox) redirects to `?scene=preview-field`.

## Scenes

A scene is a TypeScript module in `client/src/app/features/lab/scenes/` exporting a `LabScene` (`scene.model.ts`),
listed in `scenes/index.ts`. Three kinds, plus endings (below):

| Kind | Use it for | Has a round? |
|---|---|---|
| `still` | How a mechanic looks with nothing happening: terrain, elevation, fog, ley points, Hidden tokens | no |
| `event` | One thing happening, on a small map with two or three combatants: an opportunity attack, a spell and its condition, an Intercept, an ambush | yes, usually one tick |
| `round` | A whole round with several actors, to judge how it reads when a lot happens at once | yes |

A scene gives: `id` (URL-safe), `title`, `kind`, `summary`, `lookFor` (questions to judge it by), the `map` (size and
optional terrain rows, heights, ley points), the `combatants` (`EncounterStarted` rows), the `planning` rows the scene
opens on, `positions`, `roundNumber`, optional earlier `feed` lines and `lockedIn` names, the `viewers` (player and GM
user ids), and, for events and rounds, the `resolution` (a `ResolutionPayload` with `newRoundNumber = roundNumber + 1`).

**Writing one:** copy the closest existing scene. Build every object with `testing/builders.ts` (`makeCombatantDto`,
`makePayload`, `makeTick`, `makeReaction`, …), never as full literals. `scene-helpers.ts` has `scriptFor(cast)` (`walk`,
`strike`, `queue`, `defends`, which fill in names), `planningRowsFor(cast, extras)`, `rows(w, h, cell)` for terrain and
`heightGrid(w, h, level)` for heights. Feed text should match what the server would write (see
`ResolutionFeedFormatter` and the characterization tests), so the log reads like the real thing. `scenes.spec.ts`
checks every scene (ids, everyone on the map, terrain and heights sized to it, a round only on events and rounds,
round numbers that follow on).

**Endings** (kind `ending`, H2.2b) show what comes after a battle: the result overlay on the board (`battle-end`), or the
report page (`battle-report`, `battle-report-fogged`, with `showReport`). They give an `outcome` and a `report`, which the
lab serves instead of the API; `scenes.spec.ts` checks that the report's numbers add up.

**Scenes so far:** `escape` (round: an enemy and a hero leave the map, another hero is dropped first, H2.2 PR 3a), `elevation` (still: hill, mesa, ramp, ledge), `opportunity-attack` (event), `preview-field` (round:
the old `/preview` board, a kitchen sink).

## How it plays back

The lab drives the app's own `ResolutionPlaybackService` with review controls that live play never touches:
`speed` / `setSpeed`, `paused` / `pause` / `resume`, `step`, `setTiming`, the round's `beats` and `beatIndex`, and
`receiveResolution(payload, { fastForwardTo })` (apply the first *n* beats at once, quietly: no waits, auras or floating
text, tokens jump; feed lines kept; landing mid-movement re-applies that tick's camera framing). The service is app-wide,
so the lab puts speed (the player's own, `restoreSpeed`), timing and pause back when you leave it. Players get their own
speed (1× / 1.5× / 2×, remembered) and ⏭ Skip in the round banner during live playback.

Each tick that has a walk plays as: a still pause (`framePauseMs`), the camera fitting every walk the viewer sees
(`cameraMs`; it pans, and zooms out only if it must, never below 40% or above the zoom the round started at), the paths
drawn as arrows (`pathPreviewMs`), then everyone gliding together, easing in on their first step and out on their last
(`MoveEasing`). Try it on `/lab?scene=long-march`.

Then the tick's exchanges play **one at a time**, in the order the log lists them (refused abilities, attack triggers,
attacks, heals; then, after the tick's falls and revives, stabilizes, each ability's conditions as one card on all its
targets, Call Outs, Hides and spots; a reaction during movement plays while the walk waits at its step, as a `reaction`
beat; the end of the round gives a card per combatant for periodic effects and bleedout, then one for what wears off),
each as four beats (`ExchangeStep`): `lead` (`spotlightLeadMs`: the actor ringed gold, the target
red, everyone else dimmed, the camera bringing them into view), `announce` (`announceMs`: the card over the map with the
roll, every modifier and the outcome, from `announcement.ts`), `impact` (`impactMs`: auras, numbers, HP) and `log`
(`betweenMs`: the line goes into the feed and the spotlight lets go; the round timeline shows that action's outcome
from then on). A target the exchange helps (a heal, a buff, a Stabilize) gets a green ring instead of red. A wasted one has a short card (`wastedMs`) and no
impact. HP runs down hit by hit, ending the tick on the server's netted HP; someone at 0 stays up **staggered** (a dashed
red ring: the tick is simultaneous, so they still act) until everyone who fell goes down together on a card
(`defeatMs`). The beat list names the step ("Tick 1 · Attacks (card)"). Try it on `/lab?scene=busy-tick` (and `/lab?scene=round-end` for effects and the end of the round), with
`&timing=announceMs:1800,betweenMs:700` to try other pauses.
Playing a round commits its final state to the store (as in a real game), so every replay first re-seeds the scene
(`scene-seed.ts`: `ClearEncounter`, then `EncounterStarted`, `MapInitialized`, `PlanningPhaseStarted` with the timer
off, earlier feed lines and lock-ins).

## The change loop

This is how a visual change goes from "this is hard to follow" to shipped.

1. **Notice.** Something reads badly in a real game (Quick Battle) or in a scene.
2. **Capture it as a scene.** In a Quick Battle (dev build), press **📋 Copy round** right after the round that read
   badly, then paste it into the lab with **＋ Captured round**. Or write a scene, or ask an agent to ("Add an event scene
   where the Bruiser Intercepts a shot meant for the Scout"); keep it as small as shows the problem. The scene's
   `lookFor` list says what "better" means: "Can you tell who was hit, and by whom?"
3. **Write the problem down** in `docs/design/UX_NOTES.md`, one entry per problem: what's wrong, the scene and beat
   that shows it (a `/lab` URL), what good would look like. Keep it to a few lines.
4. **Ask for options.** For example: *"Come up with three new ways to show elevation and let me compare them."* The
   agent:
   - adds each option as a **variant** of the area (see Variants below): current + A, B, C. Each one changes only the
     thing being explored and is labelled in a word or two ("contour lines", "hillshade", "stepped edges"), with a
     one-line description of its idea and trade-off;
   - runs the snapshot script on the area's scenes (`npm run lab:snapshot -- --compare <area>`), looks at the images
     itself and fixes anything broken before showing you;
   - gives you the compare links (e.g. `/lab?scene=elevation&compare=elevation`) and the contact sheet.
5. **Pick.** Answer in a sentence: "B, but with A's cliff lines", or "none: try something bolder". Another round of
   options is cheap.
6. **Lock it in.** The chosen variant becomes the default, the others are deleted (don't keep dead styles around), the
   `UX_NOTES.md` entry is closed with what was chosen and why, and the scene stays as the reference for that look.
   Keep the "current" baseline variants that still help in later comparisons (like elevation's `plain`), and delete
   the rest.

## Variants and compare mode

**Areas and variants.** Each part of the battle screen whose look we explore is an **area** with named **variants**,
listed in `client/src/app/core/ux/ux-areas.ts` (`UX_AREAS`). Each area has an id, a name, a description, the
**surface** it changes (`map` or `feed`), its `defaultVariant` (what the app ships with, listed first), its variants
(id, name, one-line idea) and the `scenes` that show it well. `UxVariantsService` says which variant to draw. App-wide
that's always the defaults; the lab sets it from `?variant=`, and puts the defaults back when you leave.

The code that draws an area asks the service for its variant and looks up the matching implementation:

| Area | Variants | Implemented in |
|---|---|---|
| `elevation` | `chevrons` (default), `plain` (shading and cliffs, no slope marks: a baseline) | `ELEVATION_STYLES` in `features/encounter/map-viewport/elevation-styles.ts`: each style draws the height `shade` (over the terrain) and the `edges` (after the walls); `map-viewport` passes the chosen id to `drawMap` |

`ux-areas.spec.ts` checks that every area's variant ids match its implementations, and that its scenes exist.

**Adding a variant:** add `{ id, name, description }` to the area in `UX_AREAS`, then implement it under the same id
(for elevation, a new entry in `ELEVATION_STYLES`). **A new area:** add it to `UX_AREAS` and read
`inject(UxVariantsService).variant('<area>')` where it's drawn. Read it inside the component's reactive code (a
`computed`, an `effect` or the template), so switching variants redraws.

**Compare mode** (`?compare=<area>`, or **⇆ Compare** in Looks) swaps the board for one pane per variant, side by
side (up to three in a row), lettered **A, B, C…** with the default first and tagged "current". Each pane shows the
area's surface (the map with its action bar, or the combat log) and provides its own `UxVariantsService`
(`ComparePaneComponent`), so it draws its own variant. All panes share the store and the playback, so Play, Step and
the beat list drive every pane together. Each pane keeps its own camera. You pick by letter ("B").

## Snapshot script

`e2e/lab/snapshot.mjs` screenshots the lab and writes a contact sheet (`index.html`, each image labelled with its beat
and linked back to the lab URL) next to the images. It needs the app running (`npm start` in `client/`; no API), and
reads the scene list and areas from the lab page itself.

```bash
cd e2e
npm run lab:snapshot                                                   # every scene, compared on every area, at its start and last beat
npm run lab:snapshot -- --scenes elevation,preview-field --compare elevation --beats start,4
npm run lab:snapshot -- --scenes preview-field --compare none --beats all --focus c2 --view gm
```

Options: `--base-url` (default `$E2E_BASE_URL` or `http://localhost:4200`), `--scenes`, `--compare <areas>|all|none`,
`--variant` (with `--compare none`), `--beats start|last|all|<numbers>`, `--view`, `--focus`, `--camera fit|auto`
(default `fit`: presses Fit before each shot so framing is the same every time), `--out` (default
`lab-shots/<timestamp>`, git-ignored), `--size WxH` (default 1600x900). Each shot is only the board area (`.lab-board`).

When a look has been picked, it can be pinned against regressions with a Playwright `toHaveScreenshot` test on the same
lab URL. Screenshots differ between operating systems, though, so generate the baselines where CI runs.

## 📋 Copy round

In dev builds (`ng serve`), the Quick Battle panel has a **📋 Copy round** button. `RoundCaptureService` (started at
app start in dev builds) remembers, for the last round this screen played: the encounter's combatant rows, the planning
rows and board the round started from, the last 40 log lines and the `ResolutionCompleted` payload as this screen got
it (a fogged player's copy stays fogged). The button copies that as a scene (JSON) to the clipboard, or downloads it
where the browser won't allow the clipboard. In the lab, **＋ Captured round** takes the paste. Captured scenes live in
this browser's `localStorage` (`sceneLab.captured`). To keep one in the repo, press its ⧉: that copies it as a
`.scene.ts` module. Save it in `features/lab/scenes/` and list it in `scenes/index.ts`, then give it a real title,
`summary` and `lookFor`. A monster added mid-round isn't in a captured scene's starting rows.

## Focus on one actor and linked cameras

**Focus** (`?focus=<id>`, **Follow one**) is `ReviewFocusService`: the grid dims tokens and the log dims event lines
(by name) it says to. App-wide it's off; the lab sets it and clears it when you leave.

**Linked cameras**: the lab provides a `CameraLinkService`. Every map viewport inside it shares the pan and zoom
moves the user makes (buttons, drag, wheel, keys, centre on selected) with the others. Start framing and playback
follow aren't shared, because every pane already does the same. Untick **🔗 Link cameras** to move panes on their own.
