# UX notes — battle look & feel

Running list of how the battle looks or reads badly, and what we chose to do about it. The process is in
`SCENE_LAB.md` ("The change loop"). One entry per problem. Newest open entries first, closed ones move to the bottom.

Template:

```
## <short name>  (open | closed YYYY-MM-DD)
- Problem: what's hard to see or follow, and for whom (player / GM).
- Shown by: /lab?scene=<id>&beat=<n> (or "needs a scene")
- Good would be: what the player should be able to tell at a glance.
- Options tried: A <name>, B <name>, C <name>   (filled in when variants are made)
- Chosen: <variant> — why.                       (filled in when closed)
```

## Open

## Elevation is hard to read  (open)
- Problem: the uphill chevrons on slope edges look busy and don't read as "hill". Telling the height of a cell needs
  the Heights toggle.
- Shown by: /lab?scene=elevation
- Good would be: hill shapes and cliffs read at a glance. Slopes (walkable) and cliffs (not walkable) look clearly
  different, and you can tell which way is up.
- Options tried: —
- Chosen: —

## Busy rounds are hard to follow  (open)
- Problem: when 4+ combatants act in the same tick it's hard to tell who did what to whom, on the board and in the log.
  Every attack of a tick lands in one beat.
- Shown by: /lab?scene=busy-tick (six combatants, one tick: a Parry, a kill whose victim still strikes back, a
  two-target Cleave, a wasted attack, a heal), /lab?scene=round-end (effects and the end of the round),
  /lab?scene=preview-field (an opportunity attack mid-walk)
- Good would be: you can follow each exchange (attacker → target → result) and the log lines up with what the board is
  showing.
- Plan (2026-12-20): one exchange at a time: attacker and target lit, everyone else dimmed, the roll and its modifiers
  announced in large text in the middle of the map, then the hit lands, then the log line; a pause between. HP runs
  down hit by hit; anyone at 0 is "staggered" (still acts) and falls with the others at the end of the tick. Movement
  framing came first (closed below).
- Done for attacks, heals and attack triggers (Parry, Intercept), 2026-12-20: each plays as spotlight (0.45 s: actor
  ringed gold, target red, the rest dimmed) → card (1.4 s: "Mira → Goblin · Power Strike", "d20 14 + 3 accuracy + 2
  high ground = 19", "vs Dodge 12 = 12", HIT, "6 damage (4 roll + 2 charge)") → impact (0.65 s) → log line (0.5 s);
  a wasted one is a short card saying why. After the last exchange, everyone who fell goes down together on a "Goblin
  falls" card.
- Done for the rest of the round, 2026-12-20 (/lab?scene=round-end): a reaction during movement (opportunity attack,
  Brace, Overwatch) plays as an exchange while the walk waits at its step (a mover it drops falls right there); each
  ability's conditions are one card on all its targets ("Zara Forge · Battle Cry", EMBOLDENED, "Zara Forge, Kestrel
  until end of next round"); Stabilize, Call Out (lights the enemies it reports), Hide and spots (d20 + Perception vs 15)
  get a card each; the end of the round gives a card per combatant for periodic damage / healing and for bleeding out,
  and one for what wears off. Targets an exchange helps (heal, buff, Stabilize) get a green ring instead of red. The
  round timeline in the sidebar shows an action's outcome only once its exchange has played.
- Open question: pacing (about 3 s per exchange at 1×; a busy round is most of a minute; try
  `&timing=announceMs:1000,betweenMs:300`).
- Options tried: card placement, A Centre (`center`), B Upper third (`upper`), both over the map. Either could cover
  the pair the camera centres on (busy-tick beat 10: Goblin 1 is under the centre card).
- Chosen, 2026-12-20: a strip between the toolbar and the map, 72 px tall, while a round plays (the same height for
  every card and between them): who does what and the outcome on the first line, the roll and the detail below. It
  never covers a token, and the eye always knows where to look. It's gone while planning: kept there all the time, it
  left a 1280×720 screen too little map for a 20×20 map to fit. So the map moves down 72 px when playback starts (the
  camera reframes for the movement then anyway).

## Closed

## Movement is hard to watch on a big map  (closed 2026-12-20)
- Problem: walkers could leave the screen mid-move (the camera only panned after the fact, never zoomed out), tokens
  ticked from cell to cell at a constant speed, and everything started moving the instant the round resolved.
- Shown by: /lab?scene=long-march
- Good would be: you see where everyone starts and ends before anyone moves, and the walk reads as one smooth movement.
- Chosen: before each tick's walks: a pause, the camera fits every walk (zooming out if it has to), the paths are drawn as
  arrows (blue party, red enemies) and held, then everyone glides together, easing in and out. Pause lengths are first
  guesses (0.5 s / 0.6 s camera / 0.7 s paths): tune them with `&timing=`. Players also got ⏭ Skip and a 1× / 1.5× / 2×
  speed, and the server now waits out the real playback length before opening planning (`PlaybackEstimate`).
