# World Map & Campaign State — Design (H2.0)

> **Status:** ✅ Locked 2026-12-22. Decisions with a Q-number were settled in `ROADMAP_STRATEGIC.md` (Horizon 2 Decisions); the rest were proposed in the draft and confirmed the same day, with three changes from the draft: resting is limited by **supplies** (rations) instead of single-use campfires and paid towns (WM8), the party can be changed **wherever it rests** (WM5), and a Mystic in the party gives a **small recovery after each victory** (WM9). The decisions are locked; rewards, prices, penalties and the first map's content are starting points, tuned in play without reopening the doc. Change a decision here, with a note, if implementation shows it doesn't work.
>
> **Builds on:** `CLASSES_AND_PROGRESSION.md` (injuries CP14, XP CP12, respec CP13), `ITEMS.md` (stash, coin, loot IT8, shops IT12, haul IT9), `ENEMY_AI.md` (behaviours on encounter definitions EA4, Escape and retreat EA14), the battle preset and map file formats (`QuickBattle/Presets/`, `Maps/`).
>
> **Feeds:** the H2.4 sprint doc (world map), H2.5 (level-up on the world map), and later social and exploration systems.

---

## Goal

Turn single battles into a journey. A party of persistent characters moves across a map of connected places, chooses where to go next, fights hand-tuned battles on the existing battle maps, finds loot, rests, shops and makes choices in short events. Everything is saved as it happens. The world map has to:
- give route choices weight: HP carries over (Q10) and rest is limited, so the next fight depends on the last;
- keep some of the unknown: nodes are hidden until adjacent (Q21);
- reuse what exists: battle maps, battle presets, the encounter flow, Quick Battle's one-user-many-characters model (Q9).

---

## What exists today

- **Campaign → GameSession → Encounter** in Postgres. Quick Battle already creates a campaign (the caller is its GM), a session and an encounter from a battle preset, and the caller commands the whole party.
- **7 battle maps** (`Maps/*.json`): Farmstead, Woods, Ruins, Marsh, Night Camp, Hill Fort, Wellspring, each with party and enemy spawns.
- **16 battle presets**, each a map + combatants (party and enemies) + fog / intel settings.
- **An encounter ends** when one side has nobody standing (`EncounterEndCheck`); its Redis state is deleted. From H2.1 its result is written back once (HP, injuries), from H2.3 loot and charges.

---

## Decisions

### WM1. A node graph, in a world map file ✅ (Q19)

A world map is a JSON file in `server/src/RpgGame.Api/World/`, loaded and validated at startup by a `WorldCatalog`, like maps and presets:

```jsonc
{
  "id": "greywood", "name": "The Greywood March",
  "description": "Goblin raiders have come down from the hills.",
  "levels": [1, 5],                       // the levels it's written for (shown when starting)
  "start": "millbrook",
  "background": "greywood",                // art for the world screen (optional)
  "nodes": [
    { "id": "millbrook", "name": "Millbrook", "type": "town", "at": [8, 40],
      "shop": ["healing_potion", "firebomb", "short_sword", "padded_jacket", "shortbow"] },
    { "id": "farm", "name": "Harlow's Farm", "type": "battle", "at": [20, 34],
      "encounter": "farm-raiders" },
    { "id": "cache", "name": "Hunter's Cache", "type": "chest", "at": [30, 22],
      "contents": { "coin": 60, "items": ["healing_potion", "lens_of_far_seeing"] } }
  ],
  "paths": [["millbrook", "farm"], ["farm", "cache"]]
}
```

Paths are two-way. `at` places nodes on the world screen (a 0–100 grid, scaled to fit). The check stops the API at startup, naming the file and node, for: unknown node types, encounters, items or events; a path to a missing node; a node no path reaches from `start`; no `final` battle (WM2).

### WM2. Node types ✅ (Q20)

| Type | What it does | Once? |
|---|---|---|
| **battle** | Starts its encounter (WM6). Won: cleared, rewards. `"final": true` marks the battle that completes the map | Cleared stays cleared (Q20) |
| **rest** | A safe camp: rest without spending a ration (WM8) | Once (after that, resting there costs a ration like anywhere else) |
| **town** | Free rest + a shop + respec | Unlimited |
| **chest** | Fixed contents, taken on arrival (`ITEMS.md` IT8) | Once |
| **event** | A short text scene with choices (WM10) | Once |
| **shop** | A shop on its own (`ITEMS.md` IT12) | Unlimited |

A node with nothing left to do (cleared battle, used safe camp, opened chest, finished event) is just a place to pass through.

### WM3. Hidden until adjacent ✅ (Q21)

Each node is, for the party, one of:
- **Visited:** the party has been there. Everything shown.
- **Revealed:** next to a visited node. Name and type shown; a battle shows its difficulty ("Hard") but not its enemies; a chest shows as a chest, but not what's in it.
- **Unknown:** further away. Drawn as a "?" with the paths leading to it, so the shape of the map is visible but not what's out there.

**Scouting:** a party that includes a character with vision 10 or more (a Ranger, or a Lens of Far Seeing) reveals nodes **two** steps away instead of one. That gives an out-of-battle use to a value that already exists. Events can reveal nodes too (WM10).

### WM4. Travel ✅

The party moves one path at a time to an adjacent node, for free: no time, food or travel cost. Arriving at a node triggers it: a battle starts (after a confirmation that names its difficulty), a chest opens, an event begins, a rest or shop screen opens. The party can always move back through visited nodes. Limits on resting (WM8) are what make the route matter, not the travel itself.

### WM5. The party ✅ (Q9 solo)

- **A world map run is a campaign.** Starting one picks a world map file and up to **4** of the user's characters as the party. It reuses `Campaign` (the user is its owner / GM, as in Quick Battle) and adds the progress (WM12).
- **The party** owns the coin and the stash (`ITEMS.md` IT5) and lists its characters. A character belongs to at most **one active campaign**, and keeps its level, gear and injuries wherever it goes.
- **Changing the party:** wherever the party rests (WM8), characters can be swapped with others from the user's roster that aren't in another campaign. Benched characters get no XP (CP12).
- **Group play later:** the party gets member users, and a leader who makes travel choices. Nothing here should rule that out (Q9).

### WM6. Encounter definitions ✅ (Q22)

A battle node names an **encounter definition**: a battle preset without the party. Definitions live in `server/src/RpgGame.Api/Encounters/*.json`:

```jsonc
{
  "id": "farm-raiders", "name": "Raiders at the Farm", "difficulty": "standard",   // standard | hard | boss
  "map": "farmstead", "fog": true,
  "enemies": [
    { "name": "Goblin",        "profile": "grunt", "at": [12, 3], "behaviour": "instinctive" },
    { "name": "Goblin Archer", "profile": "grunt", "at": [20, 2], "abilities": ["twin_shot"], "carries": ["healing_potion"] }
  ],
  "partySpawns": [[3, 18], [4, 18], [5, 18], [6, 18]],   // optional: else the map's party spawns
  "items": [ { "at": [9, 10], "item": "firebomb" } ],    // battlefield pickups (H2.3b)
  "rewards": { "xp": 100, "coin": 40, "items": [], "roll": [ { "item": "healing_potion", "chance": 50 } ] }
}
```

Fixed and hand-tuned (Q22): enemies don't scale to the party. Difficulty is a label that also sets the default XP (CP12: 100 / 150 / 300) and coin (IT11: 40 / 60 / 150). Later areas use stronger monster profiles (CP6's enemy ladder: Grunt → Veteran → Elite). **Battle presets can reference a definition** (`"encounter": "farm-raiders"` + their own party), so a world-map battle can be tried in Quick Battle without copying it.

### WM7. How a battle ends on the world map ✅

- **Victory:** the node is cleared. Rewards (XP, coin, items, rolls), the haul and charges spent are written once (H2.1 "results saved once"). Fallen characters get their injury (CP14). A results screen shows it all, with any pending level-ups (CP13), then the world map.
- **Wipe** (nobody in the party standing): the party wakes at the **last rest point** (the last node it rested at, or the start). Everyone gets their injury, as usual. The haul is lost (IT9) and so is **25% of the party's coin**. The battle node stays uncleared and its encounter resets to full. Then the party rests there (CP14), without spending a ration.
- **Retreat** (every standing party character Escaped, `ENEMY_AI.md` EA14): the party goes back to the node it came from. The node stays uncleared and resets. Escaped characters are fine. **Downed or Stable characters left behind are dragged out with 2 injuries instead of 1.** The haul is **kept**: getting out with loot is the point of retreating. No coin is lost.

### WM8. Resting, limited by supplies ✅

Resting restores every party character to full HP, removes all injuries (CP14), refills rechargeable items (`ITEMS.md` IT6) and lets the party change its members (WM5). It doesn't restock consumables. The party can rest **at any node** outside battle (not in the middle of an event), and it costs:
- **A town:** free.
- **A safe camp (rest node), the first time:** free.
- **Anywhere else:** **1 ration** for the whole party.

**Rations** are a stash item (`ITEMS.md`): 15 coin at towns and shops, found in chests and events, at most **5** carried, and a new campaign starts with **3**. So the route matters: a hurt party weighs the next battle against a ration, a detour to an unused safe camp, or the walk back to town. Respec (CP13) is offered at towns.

*Changed from the draft (single-use campfires, 10 coin a character at towns), 2026-12-22.*

### WM9. Healing between battles ✅

Outside battle, the party can use **consumables** (a Healing Potion heals as in battle, spending its charge) from the stash or quick-use slots. **Class abilities can't be used outside battle.** Instead, a **Mystic** in the party gives a small recovery after each **victory**: its trait *Tend Wounds* (`CLASSES_AND_PROGRESSION.md`) heals every party character 2 + half the Mystic's level (rounded down) HP, up to max, once per battle whatever the number of Mystics, applied with the battle's result. (Q10 left out-of-battle healing open.)

*Changed from the draft (consumables only), 2026-12-22.*

### WM10. Events ✅

An event is a short scene in `server/src/RpgGame.Api/Events/*.json`: some text and two or three **choices**. A choice can **require** something (a class in the party, "[Rogue] Pick the lock"; an item; some coin) and leads to **outcomes**, possibly with a chance (rolled with seeded dice, the odds shown in words: "likely", "a long shot"):

| Outcome | Example |
|---|---|
| Items, coin, XP | "The traveller gives you a Healing Potion" |
| HP change | "The rockfall hurts everyone for 4" |
| A condition for the **next battle** | "Blessed at the start of your next battle" (put on at the encounter's start, then counts down as usual) |
| A battle | "It was an ambush!" (an encounter definition; winning finishes the event) |
| Reveal nodes | "From the tower you see the road ahead" |

Class requirements give classes a role outside battle, a first step toward the exploration and social systems planned later in Horizon 2.

### WM11. Shops ✅ (Q18, `ITEMS.md` IT12)

On shop and town nodes: a fixed list from the world map file, unlimited stock unless the file says otherwise, buying at the catalog price and selling at half.

### WM12. Campaign state in Postgres ✅

- `Campaign` gains `WorldMapId` and a status (`Active` / `Completed` / `Abandoned`).
- `CampaignProgress`: current node, last rest point, and per node: visited, cleared, used, opened or done; the event outcomes chosen.
- `Party` (from `ITEMS.md`): campaign, coin, stash, characters.
- `Encounter` gains `WorldNodeId` (null for Quick Battle and GM sessions).
- Saved on every change (travel, choice, purchase, rest) in one transaction each. No Redis: the world map isn't real-time. A battle still uses Redis as now, and a broken battle can be rejoined at planning (Q27).

### WM13. The world screen ✅

A new screen (Angular route `/world/:campaignId`): the node graph on a background, the party's token, node icons by type with "?" for unknown nodes, paths, and the next steps highlighted. A side panel shows the party (HP bars, injuries, a level-up badge), the coin, and buttons for the stash / equipment and quick-use slots. Clicking a revealed adjacent node travels there. Battles use the existing combat layout; afterwards a results screen leads back. The lobby gets **Continue campaign** and **New campaign** next to Quick Battle.

### WM14. Completing a map ✅

Winning the `final` battle completes the campaign: a summary screen (battles won, loot, levels gained), then the characters are free for a new campaign, keeping everything. With one world map, "new campaign" means replaying it with stronger characters. More maps are content.

---

## The first world map (draft content)

**The Greywood March**: levels 1 to about 4, 14 nodes, 7 battles plus a boss, every existing battle map used once. Played start to finish, it gives about 1,150 XP (about level 5 by CP12's table).

| Node | Type | Map / contents | Difficulty |
|---|---|---|---|
| Millbrook | town (start) | Shop: rations, potions, firebombs, common gear | — |
| Harlow's Farm | battle | Farmstead: goblin raiders | standard |
| Old Road | event | An injured traveller: help (lose a potion, gain XP and a reveal) / rob ([Rogue]) / walk on | — |
| Greywood | battle | Woods: Hidden goblin archers | standard |
| Hunter's Cache | chest | Coin, Lens of Far Seeing | — |
| Sedge Fen | battle | Marsh: goblins and a Brute at the bridge | hard |
| Ranger's Camp | rest | Safe camp | — |
| Fallen Temple | battle | Ruins: archers behind the colonnade | standard |
| Wayshrine | event | A ley shrine: pray (Blessed next battle) / take the offering (coin, a chance of being Hexed) / [Arcanist] attune (+XP) | — |
| Wellspring | battle | Wellspring: an Adept shaman on the heart | hard |
| Peddler | shop | Uncommon gear, Revival Draught | — |
| War Camp | battle | Night Camp: fogged goblin camp | standard |
| Watchtower Ruin | rest | Safe camp | — |
| Hill Fort | battle, final | Hill Fort: the goblin chief | boss |

Two routes lead from the Farm (through Greywood or the Fen) and meet at the Temple. The Peddler and the second safe camp sit on side branches.

---

## Slicing (for the H2.4 sprint doc)

Needs H2.1 (persistent characters) and H2.3 (items). Without H2.3, chests and rewards give coin and XP only.

- **PR 1, the map and battles:** `WorldCatalog`, `EncounterCatalog` (presets may reference definitions), campaign / progress / party models, New / Continue campaign, the world screen with travel and hidden nodes, battle nodes launching their encounter and coming back (victory, wipe, retreat), the results screen.
- **PR 2, rest, chests, towns:** resting with rations, safe camps and towns, chests, changing the party, respec at towns, healing with consumables on the map, Tend Wounds.
- **PR 3, events:** the event catalog, requirements, outcomes, next-battle conditions.
- **PR 4, shops and the first map's content:** shops, the Greywood March, completing a campaign.

---

## Changes to other docs when this locks

Done when this doc was locked (2026-12-22): `CLASSES_AND_PROGRESSION.md` (CP14's rest point and resting; the Mystic's *Tend Wounds*), `ITEMS.md` (rations; wipe and retreat and the haul), `ENEMY_AI.md` EA14 (retreat costs settled), `GAME_DESIGN.md` ("The World Map"), `ROADMAP_STRATEGIC.md` (H2.4 PR plan; doc locked).

---

## Resolved questions (2026-12-22)

1. **Limits on resting:** supplies. Resting anywhere outside battle costs 1 ration for the party; towns are free; safe camps are free once (WM8; draft had single-use campfires and paid towns).
2. **Wipe:** lose the haul and 25% of coin, wake at the last rest point; the encounter resets (WM7).
3. **Retreat:** as drafted: back one node, the encounter resets, the haul is kept, no coin lost, Downed allies left behind take 2 injuries (WM7).
4. **Scouting:** a party member with vision 10+ reveals two steps ahead (WM3).
5. **Party:** up to 4 characters, changed wherever the party rests (WM5; draft had towns only).
6. **Healing between battles:** consumables, plus the Mystic's *Tend Wounds* after each victory; no class abilities outside battle (WM9; draft had consumables only).
7. **Events:** in H2.4 (PR 3) as drafted (WM10).
8. **The first map:** The Greywood March as drafted: 14 nodes, levels 1–4.
