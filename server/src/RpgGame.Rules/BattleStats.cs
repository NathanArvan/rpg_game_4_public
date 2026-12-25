namespace RpgGame.Rules;

/// <summary>
/// What each combatant did in a round, as counters that add up across rounds (H2.2b, SPRINT_H2_2B M1–M6). Pure: it reads
/// the state a round started from and its <see cref="RoundOutcome"/>. Battle reports and the balance harness both use it.
/// </summary>
/// <remarks>
/// Only counts and sums are kept, never percentages: hit % is <see cref="CombatantStats.Hits"/> ÷
/// <see cref="CombatantStats.AttacksRolled"/>, worked out when shown.
/// </remarks>
public static class BattleStats
{
    /// <summary>The names a <see cref="CombatantStats.Actions"/> entry has when it isn't an ability id.</summary>
    public const string Melee = "melee_attack", Ranged = "ranged_attack", Opportunity = "opportunity_attack";

    /// <summary>The names of the modifiers in <see cref="CombatantStats.Swings"/> (M6).</summary>
    public const string HighGround = "high_ground", Ambush = "ambush", ChannelingSwing = "channeling",
        ConditionsSwing = "conditions", TraitsSwing = "traits", Reaction = "reaction";

    /// <summary>The chance that a roll hits: d20 + accuracy ≥ Dodge. There's no natural 1 or 20 rule (M5).</summary>
    public static double HitChance(AttackRoll roll) => Math.Clamp((21 + roll.Accuracy - roll.TargetDodge) / 20.0, 0, 1);

    /// <summary>One round's stats, by combatant id: an entry for every combatant in the encounter.</summary>
    public static Dictionary<string, CombatantStats> OfRound(EncounterState start, RoundOutcome outcome, RulesConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(outcome);
        config ??= RulesConfig.Default;

        var round = new Round(start);
        foreach (var c in start.Combatants)
        {
            var s = round.Stats[c.Id];
            var end = outcome.Next.Combatants.First(n => n.Id == c.Id);
            (s.StartHp, s.EndHp, s.MaxHp, s.EndStatus) = (c.Hp, end.Hp, c.MaxHp, end.Status);
            if (c.IsDefeated) continue;
            s.RoundsStanding = 1;
            var budget = Channeling.WithBudget(c, start.Map);
            if (ConditionMath.CannotAct(c.Profile, budget)) continue;
            s.ApAvailable = ConditionMath.EffectiveMaxAp(c.Profile, budget);
            if (outcome.ResolvedPlans.TryGetValue(c.Id, out var queue))
                s.ApSpent = PlanValidator.ApCost(queue, c.Profile, config);
        }

        foreach (var tick in outcome.Ticks)
        {
            foreach (var m in tick.Movements)
                round.Stats[m.CombatantId].CellsMoved += Math.Max(0, m.Path.Count - 1);

            CountReactions(round, tick);

            // The Attack phase: every attack and heal on one target was netted together.
            foreach (var a in tick.Attacks) CountAttack(round, a, KeyOf(a));
            Net(round,
                tick.Attacks.Where(a => !a.Wasted).Select(a => Damage(a, KeyOf(a))),
                tick.Heals.Where(h => !h.Wasted).Select(h => new Change(h.TargetId, h.HealerId, h.AbilityId, h.Amount, h.TargetHpBefore, h.TargetHpAfter)));
            foreach (var h in tick.Heals.Where(h => h.Revived).DistinctBy(h => (h.HealerId, h.TargetId)))
                round.Stats[h.HealerId].Revives++;

            foreach (var u in tick.AbilityUses.Where(u => u.WastedReason is not (WastedReason.NotInLoadout or WastedReason.OnCooldown)))
                round.Stats[u.CombatantId].Action(u.AbilityId).Uses++;
            foreach (var e in tick.Effects.Where(e => e is { Type: EffectType.Stabilize, Wasted: false }))
                round.Stats[e.CombatantId].Stabilizes++;
            foreach (var c in tick.Conditions.Where(c => c.AbilityId is not null)) // not Defend's Guarded
            {
                if (c.Result is ConditionResultKind.Applied or ConditionResultKind.Refreshed) round.Stats[c.SourceId].ConditionsApplied++;
                if (c.Result == ConditionResultKind.Resisted) round.Stats[c.SourceId].ConditionsResisted++;
            }
            foreach (var b in tick.Blocked) round.Stats[b.CombatantId].ActionsBlocked++;

            foreach (var (id, queue) in outcome.ResolvedPlans)
                if (tick.Index < queue.Count && WasWasted(tick, id, queue[tick.Index]))
                    round.Stats[id].ApWasted += config.ApCost(queue[tick.Index], round.Combatants[id].Profile);
        }

        // Damage over time is credited to whoever applied the condition (M4).
        Net(round,
            outcome.PeriodicEffects.Where(p => p.Kind == PeriodicKind.Damage)
                .Select(p => new Change(p.CombatantId, p.SourceId, null, p.Amount, p.HpBefore, p.HpAfter, p.Fell, Periodic: true)),
            outcome.PeriodicEffects.Where(p => p.Kind == PeriodicKind.Heal)
                .Select(p => new Change(p.CombatantId, p.SourceId, null, p.Amount, p.HpBefore, p.HpAfter)));

        return round.Stats;
    }

    private sealed class Round(EncounterState start)
    {
        public Dictionary<string, CombatantState> Combatants { get; } = start.Combatants.ToDictionary(c => c.Id);
        public Dictionary<string, CombatantStats> Stats { get; } = start.Combatants.ToDictionary(c => c.Id, _ => new CombatantStats());

        public bool Enemies(string a, string b) => Relations.Between(Combatants[a], Combatants[b]) == Relation.Enemy;

        /// <summary>The stats of <paramref name="sourceId"/> when it's an enemy of <paramref name="targetId"/>, else null.</summary>
        public CombatantStats? EnemySource(string? sourceId, string targetId) =>
            sourceId is not null && Combatants.ContainsKey(sourceId) && Enemies(sourceId, targetId) ? Stats[sourceId] : null;
    }

    /// <summary>An HP change on one target, as rolled, with the target's HP around the batch it was netted in.</summary>
    private sealed record Change(
        string TargetId, string? SourceId, string? Action, int Amount, int HpBefore, int HpAfter,
        bool Fell = false, bool Periodic = false, bool Intercepted = false);

    /// <summary>What an attack is listed under in <see cref="CombatantStats.Actions"/>.</summary>
    private static string KeyOf(AttackOutcome a) =>
        a.AbilityId ?? (a.AttackType == ActionType.MeleeAttack ? Melee : Ranged);

    private static Change Damage(AttackOutcome a, string key) =>
        new(a.TargetId, a.AttackerId, key, a.Damage, a.TargetHpBefore, a.TargetHpAfter,
            Fell: a.TargetDefeated, Intercepted: a.InterceptedFromId is not null);

    private static void CountReactions(Round round, TickOutcome tick)
    {
        foreach (var w in tick.Watching)
        {
            round.Stats[w.CombatantId].ReactionsPrepared++;
            round.Stats[w.CombatantId].Action(w.AbilityId).Uses++;
        }
        // A prepared ability with several attacks is one reaction with several outcomes.
        foreach (var r in tick.Reactions.Where(r => r.Kind == ReactionKind.Prepared).DistinctBy(r => (r.ReactorId, r.AbilityId, r.Step)))
            round.Stats[r.ReactorId].ReactionsFired++;

        // Each movement step's reactions were their own netted batch (attack triggers, at step 0, make no attack themselves).
        foreach (var step in tick.Reactions.Where(r => r.Attack is not null).GroupBy(r => r.Step))
        {
            var damage = new List<Change>();
            foreach (var r in step)
            {
                var key = r.Kind == ReactionKind.Opportunity ? Opportunity : KeyOf(r.Attack!);
                CountAttack(round, r.Attack!, key);
                damage.Add(Damage(r.Attack!, key));
                if (r.Kind != ReactionKind.Opportunity) continue;
                round.Stats[r.ReactorId].OpportunityAttacksMade++;
                round.Stats[r.TriggerId].OpportunityAttacksProvoked++;
            }
            Net(round, damage, []);
        }
    }

    /// <summary>Rolls, hits, waste and swings of one attack. Its damage is counted by <see cref="Net"/>.</summary>
    private static void CountAttack(Round round, AttackOutcome a, string key)
    {
        var attacker = round.Stats[a.AttackerId];
        var action = attacker.Action(key);
        // An ability's uses are counted per activation; a basic attack is its own.
        if (a.AbilityId is null) action.Uses++;
        if (a.Wasted)
        {
            attacker.AttacksWasted[a.WastedReason] = attacker.AttacksWasted.GetValueOrDefault(a.WastedReason) + 1;
            action.Wasted++;
            return; // nothing was rolled, so it's in neither hit % nor dodge % (M3)
        }

        var target = round.Stats[a.TargetId];
        if (a.InterceptedFromId is not null) target.AttacksIntercepted++;
        if (a.FinishingBlow && a.Hit) attacker.FinishingBlows++;
        if (a.Roll is not { } roll) return; // it can't miss

        double chance = HitChance(roll);
        attacker.AttacksRolled++;
        attacker.ExpectedHits += chance;
        attacker.D20Counts[Math.Clamp(roll.D20, 1, 20) - 1]++;
        action.Rolled++;
        target.AttacksAgainst++;
        target.ExpectedHitsAgainst += chance;
        if (a.Hit)
        {
            attacker.Hits++;
            action.Hits++;
        }
        else target.MissesAgainst++;

        // Swings (M6): would the result have been different without this modifier?
        int margin = roll.Total - roll.TargetDodge;
        Swung(attacker, HighGround, margin, roll.HeightAccuracy);
        Swung(attacker, Ambush, margin, roll.AmbushAccuracy);
        Swung(attacker, ChannelingSwing, margin, roll.ChannelingAccuracy);
        Swung(attacker, ConditionsSwing, margin, roll.ConditionAccuracy);
        Swung(attacker, TraitsSwing, margin, roll.TraitAccuracy);
        Dodged(target, ChannelingSwing, margin, roll.ChannelingDodge);
        Dodged(target, ConditionsSwing, margin, roll.ConditionDodge);
        Dodged(target, TraitsSwing, margin, roll.TraitDodge);
        Dodged(target, Reaction, margin, roll.ReactionDodge);
    }

    private static void Swung(CombatantStats attacker, string modifier, int margin, int accuracy)
    {
        bool hit = margin >= 0, without = margin - accuracy >= 0;
        if (hit == without) return;
        if (hit) attacker.Swing(modifier).HitsGained++;
        else attacker.Swing(modifier).HitsLost++;
    }

    private static void Dodged(CombatantStats target, string modifier, int margin, int dodge)
    {
        bool hit = margin >= 0, without = margin + dodge >= 0;
        if (hit == without) return;
        if (hit) target.Swing(modifier).HitsSuffered++;
        else target.Swing(modifier).HitsAvoided++;
    }

    /// <summary>
    /// Shares out the HP that one netted batch really changed (M3). Healing in the batch absorbs damage first, so a target
    /// can take its HP before plus all the healing; damage past that is overkill, taken off the last attacks in log order (the
    /// order playback runs HP down in), and the attack that reaches 0 is credited with the fall. Healing that didn't end up
    /// on the target (over max HP, or undone by a finishing blow) is overheal, taken off the last heals.
    /// </summary>
    private static void Net(Round round, IEnumerable<Change> damage, IEnumerable<Change> healing)
    {
        var heals = healing.ToLookup(h => h.TargetId);
        var hits = damage.ToLookup(d => d.TargetId);
        foreach (var targetId in hits.Select(g => g.Key).Concat(heals.Select(g => g.Key)).Distinct())
        {
            var target = round.Stats[targetId];
            var any = hits[targetId].Concat(heals[targetId]).First();
            int pool = any.HpBefore + heals[targetId].Sum(h => h.Amount);

            int left = pool;
            bool credited = false;
            foreach (var d in hits[targetId])
            {
                int dealt = Math.Min(d.Amount, left);
                left -= dealt;
                target.DamageTaken += dealt;
                if (d.Intercepted) target.DamageIntercepted += dealt;
                if (d.Action == Opportunity) target.OpportunityDamageTaken += dealt;
                if (d.Fell && !credited && left == 0)
                {
                    credited = true;
                    // A finishing blow kills someone who had already fallen.
                    if (any.HpBefore > 0) target.Falls++;
                    if (any.HpBefore > 0 && round.EnemySource(d.SourceId, targetId) is { } killer) killer.FallsCaused++;
                }

                if (d.SourceId is null || !round.Stats.TryGetValue(d.SourceId, out var source)) continue;
                if (!round.Enemies(d.SourceId, targetId))
                {
                    source.DamageToAllies += dealt;
                    continue;
                }
                source.DamageDealt += dealt;
                source.Overkill += d.Amount - dealt;
                if (d.Periodic) source.PeriodicDamage += dealt;
                else source.BiggestHit = Math.Max(source.BiggestHit, d.Amount);
                if (d.Action == Opportunity) source.OpportunityDamageDealt += dealt;
                if (d.Action is not null) source.Action(d.Action).Damage += dealt;
            }

            int over = Math.Max(0, left - any.HpAfter);
            foreach (var h in heals[targetId].Reverse())
            {
                int wasted = Math.Min(h.Amount, over);
                over -= wasted;
                int healed = h.Amount - wasted;
                target.HealingReceived += healed;
                if (h.SourceId is null || !round.Stats.TryGetValue(h.SourceId, out var healer)) continue;
                healer.HealingDone += healed;
                healer.Overheal += wasted;
                if (h.Action is not null) healer.Action(h.Action).Healing += healed;
            }
        }
    }

    /// <summary>Whether the action <paramref name="id"/> had queued at this tick went ahead and achieved nothing.</summary>
    private static bool WasWasted(TickOutcome tick, string id, PlannedAction action)
    {
        switch (action.Type)
        {
            case ActionType.MeleeAttack or ActionType.RangedAttack:
                return tick.Attacks.Any(a => a.AttackerId == id && a.Wasted);
            case ActionType.Stabilize:
                return tick.Effects.Any(e => e.CombatantId == id && e is { Type: EffectType.Stabilize, Wasted: true });
            case ActionType.Escape:
                return tick.Escapes.Any(e => e.CombatantId == id && !e.Success);
            case ActionType.Ability:
                if (tick.AbilityUses.Any(u => u.CombatantId == id && u.Wasted)) return true;
                var results = tick.Attacks.Where(a => a.AttackerId == id).Select(a => a.Wasted)
                    .Concat(tick.Heals.Where(h => h.HealerId == id).Select(h => h.Wasted))
                    .Concat(tick.Conditions.Where(c => c.SourceId == id && c.AbilityId is not null).Select(c => c.Wasted))
                    .ToList();
                return results.Count > 0 && results.All(w => w);
            default:
                return false;
        }
    }
}

/// <summary>
/// One combatant's counters over a round or, added up, a battle (SPRINT_H2_2B M2). Plain mutable numbers so they add up and
/// serialize simply.
/// </summary>
public sealed class CombatantStats
{
    // ----- Attacking -----

    /// <summary>Attacks that rolled a d20: the base of hit %. Reactions included; wasted attacks and ones that can't miss aren't.</summary>
    public int AttacksRolled { get; set; }
    public int Hits { get; set; }
    /// <summary>The hits these rolls should have given on average (M5): the sum of each one's chance to hit.</summary>
    public double ExpectedHits { get; set; }
    /// <summary>Attacks that never rolled, by reason.</summary>
    public Dictionary<WastedReason, int> AttacksWasted { get; set; } = [];
    /// <summary>HP taken off enemies, damage over time included. Damage past 0 HP is <see cref="Overkill"/>.</summary>
    public int DamageDealt { get; set; }
    public int Overkill { get; set; }
    /// <summary>The part of <see cref="DamageDealt"/> from conditions this combatant applied.</summary>
    public int PeriodicDamage { get; set; }
    public int DamageToAllies { get; set; }
    /// <summary>The most damage one attack rolled, overkill included.</summary>
    public int BiggestHit { get; set; }
    /// <summary>Enemies it dropped to 0 HP.</summary>
    public int FallsCaused { get; set; }
    public int FinishingBlows { get; set; }

    // ----- Dice -----

    /// <summary>How often each number came up on its attack d20s: index 0 is a 1, index 19 a 20.</summary>
    public int[] D20Counts { get; set; } = new int[20];

    // ----- Defending -----

    /// <summary>Attacks rolled against it: the base of dodge %.</summary>
    public int AttacksAgainst { get; set; }
    public int MissesAgainst { get; set; }
    public double ExpectedHitsAgainst { get; set; }
    /// <summary>HP lost, whatever the source.</summary>
    public int DamageTaken { get; set; }
    /// <summary>Times it dropped to 0 HP.</summary>
    public int Falls { get; set; }
    /// <summary>Attacks meant for an ally that it took instead, and the damage they did to it.</summary>
    public int AttacksIntercepted { get; set; }
    public int DamageIntercepted { get; set; }

    // ----- Support -----

    /// <summary>HP it really gave back; healing over max HP is <see cref="Overheal"/>.</summary>
    public int HealingDone { get; set; }
    public int Overheal { get; set; }
    public int HealingReceived { get; set; }
    public int Revives { get; set; }
    public int Stabilizes { get; set; }
    /// <summary>Conditions its abilities put on anyone (refreshed ones included), and ones that were resisted.</summary>
    public int ConditionsApplied { get; set; }
    public int ConditionsResisted { get; set; }

    // ----- Economy -----

    /// <summary>AP it could spend in the rounds it started standing and able to act.</summary>
    public int ApAvailable { get; set; }
    /// <summary>The cost of its queues, whether or not every action was reached.</summary>
    public int ApSpent { get; set; }
    /// <summary>The part of <see cref="ApSpent"/> on attacks, abilities and Stabilizes that did nothing (a miss isn't waste).</summary>
    public int ApWasted { get; set; }
    /// <summary>Actions a condition stopped (Stunned, Rooted).</summary>
    public int ActionsBlocked { get; set; }
    public int CellsMoved { get; set; }
    /// <summary>Rounds it started standing.</summary>
    public int RoundsStanding { get; set; }

    // ----- Reactions -----

    public int OpportunityAttacksMade { get; set; }
    public int OpportunityDamageDealt { get; set; }
    public int OpportunityAttacksProvoked { get; set; }
    public int OpportunityDamageTaken { get; set; }
    public int ReactionsPrepared { get; set; }
    public int ReactionsFired { get; set; }

    // ----- Breakdowns -----

    /// <summary>By ability id, or <see cref="BattleStats.Melee"/> / <see cref="BattleStats.Ranged"/> / <see cref="BattleStats.Opportunity"/>.</summary>
    public Dictionary<string, ActionStats> Actions { get; set; } = [];
    /// <summary>By modifier: the results it decided (M6).</summary>
    public Dictionary<string, SwingStats> Swings { get; set; } = [];

    // ----- State -----

    /// <summary>HP at the start of the first round counted and the end of the last.</summary>
    public int StartHp { get; set; }
    public int EndHp { get; set; }
    public int MaxHp { get; set; }
    public CombatantStatus EndStatus { get; set; }

    internal ActionStats Action(string key) => Actions.TryGetValue(key, out var a) ? a : Actions[key] = new ActionStats();
    internal SwingStats Swing(string key) => Swings.TryGetValue(key, out var s) ? s : Swings[key] = new SwingStats();

    /// <summary>Adds a later round (or, for a group of combatants, another one's battle) to these counters.</summary>
    public void Add(CombatantStats later)
    {
        AttacksRolled += later.AttacksRolled;
        Hits += later.Hits;
        ExpectedHits += later.ExpectedHits;
        foreach (var (reason, n) in later.AttacksWasted) AttacksWasted[reason] = AttacksWasted.GetValueOrDefault(reason) + n;
        DamageDealt += later.DamageDealt;
        Overkill += later.Overkill;
        PeriodicDamage += later.PeriodicDamage;
        DamageToAllies += later.DamageToAllies;
        BiggestHit = Math.Max(BiggestHit, later.BiggestHit);
        FallsCaused += later.FallsCaused;
        FinishingBlows += later.FinishingBlows;
        for (int i = 0; i < 20; i++) D20Counts[i] += later.D20Counts[i];
        AttacksAgainst += later.AttacksAgainst;
        MissesAgainst += later.MissesAgainst;
        ExpectedHitsAgainst += later.ExpectedHitsAgainst;
        DamageTaken += later.DamageTaken;
        Falls += later.Falls;
        AttacksIntercepted += later.AttacksIntercepted;
        DamageIntercepted += later.DamageIntercepted;
        HealingDone += later.HealingDone;
        Overheal += later.Overheal;
        HealingReceived += later.HealingReceived;
        Revives += later.Revives;
        Stabilizes += later.Stabilizes;
        ConditionsApplied += later.ConditionsApplied;
        ConditionsResisted += later.ConditionsResisted;
        ApAvailable += later.ApAvailable;
        ApSpent += later.ApSpent;
        ApWasted += later.ApWasted;
        ActionsBlocked += later.ActionsBlocked;
        CellsMoved += later.CellsMoved;
        RoundsStanding += later.RoundsStanding;
        OpportunityAttacksMade += later.OpportunityAttacksMade;
        OpportunityDamageDealt += later.OpportunityDamageDealt;
        OpportunityAttacksProvoked += later.OpportunityAttacksProvoked;
        OpportunityDamageTaken += later.OpportunityDamageTaken;
        ReactionsPrepared += later.ReactionsPrepared;
        ReactionsFired += later.ReactionsFired;
        foreach (var (key, a) in later.Actions) Action(key).Add(a);
        foreach (var (key, s) in later.Swings) Swing(key).Add(s);
        (EndHp, MaxHp, EndStatus) = (later.EndHp, later.MaxHp, later.EndStatus);
    }

    /// <summary>A battle's stats from its rounds, in order.</summary>
    public static CombatantStats Sum(IEnumerable<CombatantStats> rounds)
    {
        CombatantStats? total = null;
        foreach (var r in rounds)
        {
            if (total is null) total = new CombatantStats { StartHp = r.StartHp };
            total.Add(r);
        }
        return total ?? new CombatantStats();
    }
}

/// <summary>What one kind of attack or ability did for a combatant.</summary>
public sealed class ActionStats
{
    public int Uses { get; set; }
    public int Rolled { get; set; }
    public int Hits { get; set; }
    /// <summary>Attacks that never rolled (out of reach, no line of sight, …).</summary>
    public int Wasted { get; set; }
    public int Damage { get; set; }
    public int Healing { get; set; }

    internal void Add(ActionStats o)
    {
        Uses += o.Uses;
        Rolled += o.Rolled;
        Hits += o.Hits;
        Wasted += o.Wasted;
        Damage += o.Damage;
        Healing += o.Healing;
    }
}

/// <summary>The attack results one modifier decided (SPRINT_H2_2B M6): without it, each would have gone the other way.</summary>
public sealed class SwingStats
{
    /// <summary>Its own attacks that hit only thanks to the modifier.</summary>
    public int HitsGained { get; set; }
    /// <summary>Its own attacks that missed only because of it.</summary>
    public int HitsLost { get; set; }
    /// <summary>Attacks against it that missed only thanks to the modifier.</summary>
    public int HitsAvoided { get; set; }
    /// <summary>Attacks against it that hit only because of it.</summary>
    public int HitsSuffered { get; set; }

    internal void Add(SwingStats o)
    {
        HitsGained += o.HitsGained;
        HitsLost += o.HitsLost;
        HitsAvoided += o.HitsAvoided;
        HitsSuffered += o.HitsSuffered;
    }
}
