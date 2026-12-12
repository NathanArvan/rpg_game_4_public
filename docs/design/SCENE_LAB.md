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
| **Scene list** | Grouped by kind: still scenes, single events, full rounds |
| **Notes** | The scene's summary and its **Look for** list: what this scene is for, and what to judge it on |
| **Looks** | One row per UX area (see Variants below): a dropdown to draw the board in another variant, and **⇆ Compare** to see every variant side by side. While comparing, it suggests scenes that show the area well |
| **Beats** | Every playback beat of the scene's round, labelled "Tick 2 · Attacks" with what happens in it. Click one to replay the round straight to it (earlier beats are applied at once) and hold there, paused. Then you can Step or ▶ on from there |
| **Board** | The real `CombatLayoutComponent`: tracker, round timeline, round banner, map viewport, action bar, combat log |

### Everything is in the URL

```
/lab?scene=<id>&view=player|gm&beat=<n>&speed=<x>&variant=<area>:<variant>,…&compare=<area>
```

- `scene`: a scene id. An unknown or missing id opens the first scene.
- `view=gm`: see it as the GM. Leave it out for the player view.
- `beat=<n>`: replay to beat *n* (0-based, as numbered in the beat list) and hold there, paused.
- `speed`: 0.25, 0.5, 1 or 2.
- `variant=elevation:plain`: draw an area in a variant other than its default. Separate several with commas. Unknown
  areas or variants are ignored.
- `compare=elevation`: compare mode for that area (see below).

That means you can link to the exact moment something looks wrong ("`/lab?scene=preview-field&beat=4`"). An agent or a
Playwright script can open the same view. `/preview` (the old sandbox) redirects to `?scene=preview-field`.

## Scenes

A scene is a TypeScript module in `client/src/app/features/lab/scenes/` exporting a `LabScene` (`scene.model.ts`),
listed in `scenes/index.ts`. Three kinds:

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

**Scenes so far:** `elevation` (still: hill, mesa, ramp, ledge), `opportunity-attack` (event), `preview-field` (round:
the old `/preview` board, a kitchen sink).

## How it plays back

The lab drives the app's own `ResolutionPlaybackService` with review controls that live play never touches:
`speed` / `setSpeed`, `paused` / `pause` / `resume`, `step`, the round's `beats` and `beatIndex`, and
`receiveResolution(payload, { fastForwardTo })` (apply the first *n* beats at once, quietly: no waits, auras or floating
text, tokens jump; feed lines kept). The service is app-wide, so the lab puts speed and pause back when you leave it.
Playing a round commits its final state to the store (as in a real game), so every replay first re-seeds the scene
(`scene-seed.ts`: `ClearEncounter`, then `EncounterStarted`, `MapInitialized`, `PlanningPhaseStarted` with the timer
off, earlier feed lines and lock-ins).

## The change loop

This is how a visual change goes from "this is hard to follow" to shipped.

1. **Notice.** Something reads badly in a real game (Quick Battle) or in a scene.
2. **Capture it as a scene.** If no scene shows the problem, write one, or ask an agent to ("Add an event scene where
   the Bruiser Intercepts a shot meant for the Scout"). Keep it as small as shows the problem. The scene's
   `lookFor` list says what "better" means: "Can you tell who was hit, and by whom?"
3. **Write the problem down** in `docs/design/UX_NOTES.md`, one entry per problem: what's wrong, the scene and beat
   that shows it (a `/lab` URL), what good would look like. Keep it to a few lines.
4. **Ask for options.** For example: *"Come up with three new ways to show elevation and let me compare them."* The
   agent:
   - adds each option as a **variant** of the area (see Variants below): current + A, B, C. Each one changes only the
     thing being explored and is labelled in a word or two ("contour lines", "hillshade", "stepped edges"), with a
     one-line description of its idea and trade-off;
   - opens `?compare=<area>` in the area's scenes itself (Playwright screenshots) and fixes anything broken before
     showing you;
   - gives you the compare links (e.g. `/lab?scene=elevation&compare=elevation`) and the screenshots.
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

### Next

- **Snapshot script:** a Playwright script (`e2e/lab/`) that screenshots every scene × variant (at given beats) into
  one labelled comparison image. An agent reads those images itself to check its work, and a picked look can become a
  `toHaveScreenshot` regression test. Until then the agent takes the screenshots of compare mode by hand.
- **📋 Copy round:** a dev-only Quick Battle button that saves the map, the board before the round and the
  `ResolutionCompleted` payload as a new scene. Rounds from real games are the best test of whether a busy round reads
  well.
- **Focus on one actor:** dim everyone else on the board and in the log, to follow one combatant through a busy round.
- **Linked cameras** across compare panes, if comparing zoomed-in details gets fiddly.
