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
| **Beats** | Every playback beat of the scene's round, labelled "Tick 2 · Attacks" with what happens in it. Click one to replay the round straight to it (earlier beats are applied at once) and hold there, paused. Then you can Step or ▶ on from there |
| **Board** | The real `CombatLayoutComponent`: tracker, round timeline, round banner, map viewport, action bar, combat log |

### Everything is in the URL

```
/lab?scene=<id>&view=player|gm&beat=<n>&speed=<x>
```

- `scene`: a scene id. An unknown or missing id opens the first scene.
- `view=gm`: see it as the GM. Leave it out for the player view.
- `beat=<n>`: replay to beat *n* (0-based, as numbered in the beat list) and hold there, paused.
- `speed`: 0.25, 0.5, 1 or 2.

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
4. **Ask for options.** For example: *"Come up with three new ways to show elevation. Show them in the elevation and
   preview-field scenes and let me compare them."* The agent:
   - builds each option as a **variant**: a named alternative next to the current look (current + A, B, C). Each one
     changes only the thing being explored and is labelled in a word or two ("contour lines", "hillshade", "stepped
     edges");
   - looks at every variant in the named scenes itself (screenshots via Playwright) and fixes anything broken before
     showing you;
   - shows you the options side by side, each with one line on its idea and its trade-off.
5. **Pick.** Answer in a sentence: "B, but with A's cliff lines", or "none: try something bolder". Another round of
   options is cheap.
6. **Lock it in.** The chosen variant becomes the default, the others are deleted (don't keep dead styles around), the
   `UX_NOTES.md` entry is closed with what was chosen and why, and the scene stays as the reference for that look.

### Variants, compare mode and screenshots (next)

These pieces of the loop aren't built yet. Until they are, an agent showing options puts each variant behind a
temporary switch and screenshots each one in turn. The plan:

- **Variant registry:** each area that gets explored (elevation first, then feed layout, playback pacing, reaction
  cues) becomes a small record of named renderers / styles, e.g. `ELEVATION_STYLES = { chevrons, contour, hillshade, … }`,
  with the default named in one place. Picked in the lab with `?variant=elevation:contour`.
- **Compare mode:** `?compare=elevation` shows the same scene once per variant, side by side and labelled.
- **Snapshot script:** a Playwright script (`e2e/lab/`) that screenshots every scene × variant (at given beats) into one
  labelled comparison image. An agent reads those images itself to check its work, and a picked look can become a
  `toHaveScreenshot` regression test.
- **📋 Copy round:** a dev-only Quick Battle button that saves the map, the board before the round and the
  `ResolutionCompleted` payload as a new scene. Rounds from real games are the best test of whether a busy round reads
  well.
- **Focus on one actor:** dim everyone else on the board and in the log, to follow one combatant through a busy round.
