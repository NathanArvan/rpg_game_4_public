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
- Shown by: /lab?scene=preview-field (needs a bigger 6–8 actor round scene, ideally captured from a real game)
- Good would be: you can follow each exchange (attacker → target → result) and the log lines up with what the board is
  showing.
- Options tried: —
- Chosen: —

## Closed
