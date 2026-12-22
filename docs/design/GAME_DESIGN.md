# Game Design — Vision & Philosophy

> **Status:** Living document. This captures the design vision, player experience goals, and core pillars of the game. It is *not* the mechanical reference — for locked implementation decisions, see:
> - `DESIGN_SPIKE.md` — conflict resolution model, damage pipeline, placeholder stats
> - `TICK_RESOLUTION.md` — tick-based resolution loop, action queues, path-based movement, reactive actions
> - `LEY_LINES.md` — ley points, aspects, ley affinities and Channeling (supersedes the ley point / resonance parts of `MAGIC_SYSTEM.md`)
> - `MAGIC_SYSTEM.md` — the original environmental magic design; deferred internal magic sources
>
> What to build and when: `docs/roadmap/ROADMAP_STRATEGIC.md`. Horizon 1 (single encounters) is complete; Horizon 2 (connected battles: classes, persistent characters, items, a world map) is next.

---

## The Problem with Tabletop Combat

Tabletop RPG combat has two fundamental UX problems that no amount of good game mastering can fully solve. Both stem from the same root cause: the medium itself.

**Waiting.** In a traditional initiative system, one person acts while everyone else watches. A 5-player game with 4 enemies means 9 turns per round. Each player spends roughly 90% of combat doing nothing. A fight that takes 45 minutes of real time contains maybe 5 minutes of actual decision-making per player. The rest is waiting, checking phones, and losing the thread of what's happening. The longer the fight, the worse it gets — and the fights that *should* be the most exciting (boss encounters, multi-phase battles, large-scale skirmishes) are the ones where you wait the longest.

**Mental overhead.** A human GM is simultaneously tracking enemy positions, hit points, conditions, ability cooldowns, environmental effects, NPC motivations, and rules arbitration — all in their head or across scattered notes. Players are doing their own version of this: remembering which abilities are on cooldown, what conditions are active, which squares are difficult terrain, who's concentrating on what spell. The complexity ceiling of tabletop combat isn't set by what would be fun. It's set by what a table of humans can keep track of without the game grinding to a halt. Interesting mechanics get cut or simplified not because they aren't good ideas, but because adding one more thing to track breaks the experience.

These problems aren't bugs in any particular tabletop system. They're inherent limits of the medium: physical game pieces, a single shared map that everyone can see, and one human brain trying to run the world. This game is built from the ground up as a digital RPG specifically to break through those limits.

---

## Design Identity

This is a **tactics-first digital RPG** set in a fantasy world where combat revolves around simultaneous planning, environmental magic, and adaptive enemies. Characters belong to **classes** and grow with them across many battles, travelling a world map between fights and carrying what they find. Social and exploration systems are planned for later horizons, built on the same digital-first principles.

The mechanical layer is the product. The game has its own rule system — it is not a digitization of an existing tabletop RPG. Three pillars define the design, and each one exists because the digital platform makes it possible:

**1. Simultaneous planning, simultaneous resolution.** All players plan their turns at the same time. When everyone locks in, all actions — player and enemy — resolve together. No initiative order. No waiting. This directly solves the waiting problem: everyone is engaged every round, and combat that takes 45 minutes in a sequential system can resolve in 10.

**2. Per-player hidden information.** Each player sees only what their character can perceive. The map, enemy positions, and even ally status can differ between screens. The server is the omniscient narrator; each client gets a filtered view. A physical tabletop can't do this — everyone sees the same board. The digital platform makes real fog of war, real ambushes, and real scouting possible for the first time.

**3. The world reacts.** Enemies adapt their tactics, the magical landscape shifts, and the environment changes in ways that would be impossibly complex for a human GM to track in real time. The server handles all of it — hundreds of state changes per round, tracked perfectly, resolved instantly. This directly solves the mental overhead problem: the complexity ceiling is set by what's fun, not by what humans can keep in their heads.

---

## Simultaneous Turn Resolution

### How It Works

Combat flows in rounds. Each round has two phases:

```
┌─────────────────────────────────────────┐
│  PLANNING PHASE                         │
│  All players queue actions at once.     │
│  GM queues enemy actions.               │
│  A timer (configurable) counts down.    │
│  Players see planning indicators for    │
│  allies but not exact action choices.   │
└─────────────────┬───────────────────────┘
                  │ All players lock in
                  ▼
┌─────────────────────────────────────────┐
│  RESOLUTION PHASE                       │
│  Server resolves all actions using a    │
│  tick-based loop.                       │
│  Results animate/display for everyone.  │
│  New round begins.                      │
└─────────────────────────────────────────┘
```

During planning, each player queues an ordered list of actions funded by their Action Point (AP) budget. A character with 3 AP might queue Move, Move, Melee Attack — or Ranged Attack, Defend — or any combination that fits the budget. Everyone plans simultaneously. A countdown timer prevents stalling; if a player doesn't lock in, they default to Defend.

Resolution uses a **tick-based loop**. Each tick processes one action from each combatant's queue, in a fixed phase order: Movement → Attacks → Effects. Within each phase, all actions of that type resolve simultaneously. A character who queued three actions generates three ticks; a character who queued one action idles after the first tick. The mechanical details of the tick model, targeting rules, and edge cases are defined in `TICK_RESOLUTION.md`.

### Why Simultaneous Resolution Changes Everything

The obvious benefit is pacing — everyone plans at the same time, so no one waits. But the deeper impact is on the kind of game this creates.

**Anticipation replaces reaction.** In a sequential system, you see what the enemy does and then respond. Here, you have to *predict* what allies and enemies will do and plan around your predictions. Coordination becomes a skill. Miscommunication becomes a risk. The tension of locking in your plan and watching it collide with everyone else's is something sequential systems can't produce.

**Mutual kills are possible.** Two combatants can defeat each other in the same round. All damage within a tick is computed simultaneously — HP is snapshot, all deltas are calculated, then all deltas are applied at once. A character at 10 HP who takes 15 damage and receives 8 healing in the same tick ends at 3 HP, not dead. The netting model means a well-timed heal can save someone from lethal damage without needing to act "before" the attack. These rules are locked in `DESIGN_SPIKE.md`.

**Wasted actions are a real cost.** If you target an enemy and an ally kills them first, your attack is wasted. Bad prediction costs you. This creates an incentive to spread damage, coordinate targets, and read the battlefield — rather than everyone dogpiling the obvious target.

### Resolution Playback

After resolution computes, the results play back as an animated sequence that all players watch together. The server has already calculated everything; the client is rendering it. This playback should be fast (target: 3–5 seconds for a typical round), clear enough that every player understands what happened to their actions, and reviewable after the fact. The combat log matters more here than in a sequential game, because players didn't watch actions resolve one at a time.

---

## Per-Player Hidden Information

In a physical tabletop game, everyone at the table sees the same map. The digital platform removes that constraint. Each player's client renders a personalized view of the game state based on what their character can perceive.

### What Each Player Sees

Each character has a vision range. Cells outside that range are fogged. Characters with different perception capabilities see different amounts of the map. A rogue scouting ahead might see enemies that the rest of the party can't — those enemies don't appear on other players' screens until they enter someone else's vision or the scout shares the information.

Allies are always visible to each other; only enemies hide in the fog. Whether what allies see auto-shares or requires explicit communication is a setting the GM picks for each fogged encounter (built in Phase 3C, `SPRINT_3C.md` S1): **shared** (the default: every player sees what anyone in the party sees) or **callout** (each player sees only through their own characters; a character can spend 1 AP on a **Call Out** to report every enemy it sees to all its allies). What you no longer see stays on your map as a faded **last known position** for up to three rounds, and an enemy seen or reported in the round just played can still be attacked where it was: if it has moved, the attack is wasted. Environmental hazards and traps work the same way: a character with high perception might see a trap that others walk right past. The trap exists for everyone, but only the perceiving character's client renders the warning.

### Why This Matters

Information asymmetry isn't atmosphere — it creates real tactical decisions that don't exist when everyone sees the same board.

**The scout role becomes mechanical, not just narrative.** A character who moves ahead to reveal the map is doing something mechanically valuable. The party gains information it literally cannot access otherwise.

**Communication is a resource.** If information doesn't auto-share, players need to spend actions or use abilities to warn allies. During the planning phase, you might know something your allies don't — and deciding whether to spend AP telling them or spend AP fighting is a real choice.

**Ambushes work properly.** On a physical tabletop, an ambush is hard to pull off because all players can see the GM placing miniatures. Here, enemies can be genuinely hidden until they attack or are spotted. The moment of discovery is real.

**Friendly fire from imperfect information.** If you target an area you can't fully see, you might hit an ally who moved there during simultaneous resolution. This is a natural consequence of imperfect information and simultaneous action — and it's exactly the kind of consequence that creates stories.

### GM Perspective

The GM always sees the full, unfiltered map — all enemies, all traps, all environmental state. The GM's view is the source of truth. The GM can also inspect what each individual player currently perceives, which helps when narrating or making rulings.

---

## Environmental Magic

Magic in this game is an external force. It exists in the world, not inside the character. The battlefield is a magical landscape, and characters have abilities that interact with that landscape. The environment amplifies, restricts, enables, or transforms what those abilities can do.

Two systems express this idea mechanically:

**Ley points** are places on the map where ley energy surfaces: a single cell, an area, a line of cells along a river or a wall, each with a power and, optionally, an **aspect** (flame, stone, water, metal, wood, wind, holy, unholy, death, life, order, chaos). A volcanic forge has flame ley points; a consecrated shrine, holy ones; a graveyard, death. Ley points are visible to all players (the magical landscape is public information, unlike enemy positions). They're a tactical objective: a resource to fight over, like high ground or cover.

Standing on one is **Channeling** it, and what that does depends on the character: each has **ley affinities** that turn ley energy into harder melee strikes, surer shots, faster ability cooldowns, stronger healing, better defence or more movement. So a brawler, a marksman and a healer all want ley points, for different reasons. Abilities that share a ley point's aspect draw more from it, and some gain extra effects on strong matching energy or only work while Channeling.

Later, ley points change during a fight (surging, drifting, depleting; fire leaving flame energy behind, mass death leaving death energy), they connect into **ley lines** so a change at one spreads to others, and a ley point of the opposite aspect can weaken a character tied to an aspect (holy ground against the undead). Full design: `LEY_LINES.md`.

The question of how individual characters *connect* to environmental magic (pacts, physical channeling, cognitive pattern-reading) is intentionally deferred until the environmental system is playable and tested. The full mechanical design is in `MAGIC_SYSTEM.md`. With classes now central to characters, a class is the natural place for a character's ley affinities and, later, its magic source (open question in `ROADMAP_STRATEGIC.md`).

---

## Adaptive Encounters

Enemies are not static stat blocks following predetermined behavior. The server runs enemy decision-making using a rule engine that considers the current state of the encounter. This is where the digital platform's advantage over a human GM is most dramatic: tracking five enemy behaviors while managing rules, narration, and pacing is exhausting for a person. The server does it perfectly every round.

### Enemy Behavior Tiers

Not every enemy needs to be smart. Complexity matches the narrative fiction of the creature:

**Tier 1 — Instinctive.** Attacks the nearest threat. Flees when HP is low. No coordination. Beasts, undead, mindless creatures.

**Tier 2 — Tactical.** Focuses fire on wounded targets. Prioritizes squishy characters. Uses terrain for cover. Retreats to regroup. Prefers positioning on ley points when available, and prioritizes denying ley points to enemies. Trained soldiers, intelligent monsters.

**Tier 3 — Strategic.** Coordinates with other enemies. Assigns holders to ley points. Flanks while drawing attention. Reserves abilities for optimal moments. Adapts to player patterns — if the party always focuses the same target, Tier 3 enemies protect it. If a player opens every round with the same ability, enemies begin countering it. Adapts positioning when ley points drift. Times powerful abilities to coincide with ley point surges. Bosses, rival adventuring parties, military commanders.

### Dynamic Environments

The encounter map is not a static backdrop. Environmental elements change during combat, and the server tracks all of it without any mental overhead for the GM or players.

Walls can be broken, bridges can collapse, cover can be destroyed. Fire can spread to adjacent cells each round. Flooding can raise water levels. Levers, doors, and pressure plates can be activated by either side to reshape the battlefield. These physical changes also shift the magical landscape: spreading fire leaves flame ley energy, mass death leaves death energy, destroyed stone drains a stone ley point.

### How Enemies Decide

All tiers run on one decision-making core rather than separate rule sets (`ENEMY_AI.md`): a scoring AI. each round it builds candidate action queues from what a combatant can actually do (its abilities' targeting and effects) and scores them by weighted considerations — expected damage, chance to drop someone, healing, the value of a condition, and position (ley points, high ground, sight lines, threat). A tier is a set of weights plus, for the higher tiers, coordination and memory. Enemies know only what their side can see, as players do, and a losing enemy may flee and escape off the edge of the map. This keeps the AI from being rewritten every time a new ability, item or terrain feature arrives: an ability made from existing effects needs no AI change, and a new mechanic adds one consideration. The intelligent tiers are tuned once classes and items exist, because they define what smart play looks like.

Reinforcement waves can be triggered by encounter state (round count, boss HP thresholds, player positioning). Random environmental events — volcanic eruptions, shifting tides, collapsing terrain — can be seeded deterministically for replayability. Health potions, ammunition, and other resources can spawn at designated points during combat, creating incentives for map control.

---

## Character Design Philosophy

Characters are defined by their **class** and by the choices they make within it. A class is the backbone of a character's identity and of how they progress through the game: it sets where a character starts, how they grow, and which abilities they can learn. Choices inside the class, the items a character carries, and the ley points they fight over make two characters of the same class play differently.

### Classes

A class gives a character:
- **Starting combat values** — HP, movement, accuracy, dodge, AP, vision and the rest of the combat profile.
- **Growth** — how those values rise as the character levels up, so each class has its own strengths and trade-offs.
- **An ability pool** — the abilities the class can learn. At set levels the class offers a choice of two or three, so a character's path through its class is their own; the rest of the progression is fixed.
- **Proficiencies** — the kinds of weapons and armour it uses well.
- **Passive traits** — always-on class features beyond the profile's numbers.
- **Its relationship to magic** — the class's ley affinities (what Channeling does for it), and later perhaps its internal magic source.

Progression happens across many battles: characters persist between fights, carrying their wounds until they rest (falling in battle leaves an injury until the party rests, but never kills a character for good), earn experience, level up within their class, and pick up items along the way. The first version has five or six classes and about ten levels. A character keeps one class, though its level-up choices can be re-picked while resting; multiclassing may come later. The details go in `CLASSES_AND_PROGRESSION.md` (decisions in `ROADMAP_STRATEGIC.md`, Horizon 2 Decisions).

Ability choice still matters inside the tick resolution system: which phase your actions fall into, how much AP they cost, and how they interact with ley points. A class decides what's on the menu; the player decides what to take and when to use it.

*This replaces the earlier "abilities over classes" principle (a character as the sum of freely chosen abilities with prerequisites). Classes give characters a clearer identity, give progression a shape, and make balance tractable: each class's abilities and growth are tuned together.*

### Combat Values and Stats

Combat runs on **derived values** — HP, movement range, Speed priority, accuracy, dodge, damage, AP, vision range, and so on. During Horizon 1 these came from hand-authored **combat profiles** (presets such as Bruiser, Skirmisher, Scout), and monsters keep using them. For a player's character, the values are built from its **class and level** plus its **equipment**, and snapshotted when a battle starts; the rules engine only ever sees the resulting profile.

There are **no core stats** in between (decided 2026-12-22): class growth tables already decide how values rise and force trade-offs, which is what stats were meant to do. The six-stat candidate model from Horizon 1 (Power, Speed, Precision, Resilience, Focus, Influence) is kept in `DESIGN_SPIKE.md` Decision 4 and the archived roadmap for reference. Its own test still applies to any stat proposed: a stat should feed several values and force trade-offs; a stat that maps onto exactly one derived value adds a name but no decision.

### Items

Items are found in the world: as rewards for winning a battle, in chests and treasure on the world map, dropped by enemies that carried them, and lying on the battlefield to be grabbed mid-fight. Unequipped items go into a shared party stash. Each character wears a **weapon**, **armour** and a **trinket**, which change its combat values while worn (the weapon sets its damage and whether it fights in melee or at range; the class's proficiencies decide what it uses well), and carries a few consumables into battle. **Consumables** work like abilities with limited charges: they cost AP to use, and the charges spent stay spent between battles until restocked. Details in `ITEMS.md`.

### Resource Management

Every powerful ability has a cost, creating round-to-round decision tension:

**Action Points (AP)** are a per-round budget. Moving costs AP. Attacking costs AP. Abilities cost AP. Players allocate limited AP across movement, offense, defense, and utility each round by queuing an ordered list of actions. The tick model means the *order* of your actions matters — Move then Attack plays out differently than Attack then Move.

**Cooldowns** prevent ability spam. They're tracked server-side and displayed during planning. The server handles this perfectly; no one needs to remember what round they last used an ability.

**Consumable resources** — potions, ammunition, item charges — deplete across battles, not just within one, forcing strategic thinking beyond the current round and the current fight. Cooldowns and conditions reset after a battle; consumables don't (lean, to confirm in `ITEMS.md`).

---

## The World Map

Between battles, the party travels a **world map**: places joined by paths, each a battle, a town, a safe camp, a chest, a short event or a shop. Only places next to where the party has been are known; the rest are question marks until reached or scouted. HP and injuries carry from fight to fight, and resting outside towns costs supplies, so choosing the route is a tactical decision too: push on hurt, spend a ration, or head back to town. Events offer choices that depend on who's in the party ("[Rogue] Pick the lock"), the first place classes matter outside combat. Losing everyone sends the party back to its last rest; getting out alive (escaping off the battle map's edge) is a retreat that keeps what was grabbed. Details: `WORLD_MAP.md`.

---

## What the Digital Platform Makes Possible

Every major design choice in this game traces back to the same thesis: a digital RPG should do things that a physical tabletop cannot, rather than simulating one.

| Design choice | Why it needs a digital platform |
|---|---|
| Simultaneous resolution with tick-based ordering | Resolving 9+ combatants' interleaved actions with path-based movement, netting HP deltas, and checking reactive triggers at each cell transition is instant for a server. A human would need minutes per round with a calculator. |
| Per-player hidden information | Requires separate screens with server-computed vision filtering. Impossible with a shared physical map. |
| Environmental magic (ley points) | Tracking ley point powers and aspects, who is Channeling what and what each character's affinities make of it, per-ability aspect scaling, and (later) ley points that drift, surge and spread along ley lines — all updating every tick — would bury a human GM. |
| Adaptive enemy AI | Pattern recognition across rounds, coordinated multi-enemy tactics, and ley-point-aware positioning require state tracking that no GM can sustain while also running the game. |
| Dynamic environments | Fire spread, terrain destruction, hazard escalation, volatile ley point eruptions, and the cascading resonance changes they produce are tracked automatically. The GM sets the initial conditions; the server handles the physics. |
| AP-funded action queues | Validating AP budgets, enforcing action ordering, and resolving queues of varying length across all combatants in a tick loop is bookkeeping that would make tabletop combat unbearable. Here it's invisible. |

The mental overhead doesn't disappear — it moves from the humans to the server. Players think about tactics, not bookkeeping. The GM thinks about encounter design and narrative, not state tracking. The complexity ceiling is set by what's fun to play, not what's feasible to manage.

---

## Future Horizons

**Horizon 1 — Single Encounter** (complete) — tactical combat played to completion: simultaneous resolution, abilities, conditions, reactions, maps and terrain, ley points, fog of war and ambushes. Its roadmap is archived at `docs/archive/ROADMAP_HORIZON1.md`.

**Horizon 2 — Connected Battles** (next) — class-based characters who persist between battles, gain experience and level up; items found in the world and carried in an inventory; a world map whose locations hold battle maps, so a party travels from fight to fight. Social encounters and exploration systems follow within this horizon, built on the same digital-first principles (server-managed state, per-player information filtering, simultaneous action where appropriate).

**Horizon 3 — Campaign Play.** Long-running narrative arcs, world state persistence, crafting, downtime activities, and the full campaign layer. The internal magic source system (how characters personally connect to environmental magic) is designed after playtesting validates the external magic layer, and will likely attach to classes.

The current roadmap is `docs/roadmap/ROADMAP_STRATEGIC.md`.
