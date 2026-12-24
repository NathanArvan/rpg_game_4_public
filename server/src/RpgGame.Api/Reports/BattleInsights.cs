using System.Globalization;
using RpgGame.Api.Contracts.Battles;
using RpgGame.Api.Services;
using RpgGame.Domain.Entities;
using RpgGame.Rules;

namespace RpgGame.Api.Reports;

/// <summary>
/// Short feedback on each party character's choices (H2.2b, SPRINT_H2_2B I1–I3): small rules, each reading the battle's stats
/// and giving at most one line. Pure, and worked out when a report is read rather than saved, so a better rule improves old
/// reports too. A line says what happened, never what would have won.
/// </summary>
internal static class BattleInsights
{
    public const string Good = "good", Bad = "bad", Neutral = "neutral";
    private const int MaxPerCharacter = 3;

    /// <param name="Weight">How much it says about the battle, roughly 0 to 100. The highest are shown.</param>
    private sealed record Insight(string Rule, string Tone, int Weight, string Text);

    /// <summary>One character's battle: their totals, and everyone's rounds to see who fell when.</summary>
    private sealed record Battle(
        EncounterCombatant Self, CombatantStats Stats, IReadOnlyList<EncounterCombatant> Party,
        IReadOnlyList<(int Number, StoredRoundStats Stats)> Rounds)
    {
        public List<AbilityValues> Abilities => Self.Profile?.Abilities ?? [];
        public bool Used(AbilityValues a) => Stats.Actions.TryGetValue(a.Id, out var s) && s.Uses > 0;
    }

    /// <summary>In the order that breaks ties.</summary>
    private static readonly Func<Battle, Insight?>[] Rules =
        [WastedAttacks, ProvokedAttacks, UnusedAbility, DecisiveModifier, PreparedReactions, Luck, UnspentAp, Overheal, Overkill];

    /// <summary>The top lines for <paramref name="self"/>, the weightiest first.</summary>
    /// <param name="party">Every party combatant, <paramref name="self"/> included.</param>
    /// <param name="rounds">The battle's rounds, in order.</param>
    public static List<BattleInsightDto> For(
        EncounterCombatant self, StoredRoundStats totals, IReadOnlyList<EncounterCombatant> party,
        IReadOnlyList<(int Number, StoredRoundStats Stats)> rounds)
    {
        var battle = new Battle(self, totals.Combatants[self.Id.ToString()], party, rounds);
        return Rules.Select(rule => rule(battle)).OfType<Insight>()
            .OrderByDescending(i => i.Weight) // stable: ties keep the rules' order
            .Take(MaxPerCharacter)
            .Select(i => new BattleInsightDto(i.Rule, i.Tone, i.Text)).ToList();
    }

    /// <summary>"3 of 7 attacks were wasted: no line of sight." From 2, and a quarter of the attacks.</summary>
    private static Insight? WastedAttacks(Battle b)
    {
        int wasted = b.Stats.AttacksWasted.Values.Sum(), all = b.Stats.AttacksRolled + wasted;
        if (wasted < 2 || wasted * 4 < all) return null;

        var reasons = b.Stats.AttacksWasted.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).ToList();
        var why = reasons.Count == 1
            ? Reason(reasons[0].Key)
            : string.Join(", ", reasons.Select(kv => $"{kv.Value} {Reason(kv.Key)}"));
        // Attacks that can't miss (Ley Burst) aren't counted anywhere, so with one of those "of 7" would be wrong.
        bool cannotMiss = b.Stats.Actions.Values.Any(a => a is { Rolled: 0, Damage: > 0 });
        return new("wasted_attacks", Bad, 40 + Percent(wasted, all) * 6 / 10,
            cannotMiss ? $"{wasted} attacks were wasted: {why}." : $"{wasted} of {all} attacks were wasted: {why}.");
    }

    /// <summary>"Left 5 of 18 AP unspent." From 4 AP, and a fifth of what they had.</summary>
    private static Insight? UnspentAp(Battle b)
    {
        int left = b.Stats.ApAvailable - b.Stats.ApSpent;
        return left < 4 || left * 5 < b.Stats.ApAvailable ? null
            : new("unspent_ap", Bad, 30 + Percent(left, b.Stats.ApAvailable) * 6 / 10, $"Left {left} of {b.Stats.ApAvailable} AP unspent.");
    }

    /// <summary>
    /// "Never used Mend; Bram fell in round 3.": a heal for allies stayed unused though an ally fell in a round this character
    /// started standing. Otherwise, after 4 rounds standing, the abilities that were never used.
    /// </summary>
    private static Insight? UnusedAbility(Battle b)
    {
        var unused = b.Abilities.Where(a => !b.Used(a)).ToList();
        var heal = unused.FirstOrDefault(a => a.Target is { Kind: not "self", Filter: not "enemy" } && a.Effects.Any(e => e.Kind == "heal"));
        if (heal is not null && FirstAllyToFall(b) is var (name, round))
            return new("unused_heal", Bad, 70, $"Never used {heal.Name}; {name} fell in round {round}.");

        return unused.Count == 0 || b.Stats.RoundsStanding < 4 ? null
            : new("unused_ability", Neutral, 15, $"Never used {AnyOf(unused)} in {b.Stats.RoundsStanding} rounds.");
    }

    private static (string Name, int Round)? FirstAllyToFall(Battle b)
    {
        foreach (var (number, round) in b.Rounds)
        {
            if (!round.Combatants.TryGetValue(b.Self.Id.ToString(), out var self) || self.RoundsStanding == 0) continue;
            var fell = b.Party.FirstOrDefault(c => c.Id != b.Self.Id && round.Combatants.TryGetValue(c.Id.ToString(), out var s) && s.Falls > 0);
            if (fell is not null) return (fell.CharacterName, number);
        }
        return null;
    }

    /// <summary>"Provoked 3 opportunity attacks, for 14 damage." From 2 that did some damage.</summary>
    private static Insight? ProvokedAttacks(Battle b)
    {
        int provoked = b.Stats.OpportunityAttacksProvoked, damage = b.Stats.OpportunityDamageTaken;
        return provoked < 2 || damage == 0 ? null
            : new("provoked_attacks", Bad, 40 + Math.Min(100, Percent(damage, b.Stats.MaxHp)) * 6 / 10,
                $"Provoked {provoked} opportunity attacks, for {damage} damage.");
    }

    /// <summary>"High ground turned 2 misses into hits.": the modifier that decided the most results, from 2.</summary>
    private static Insight? DecisiveModifier(Battle b)
    {
        var best = b.Stats.Swings.OrderBy(kv => kv.Key, StringComparer.Ordinal).SelectMany(kv =>
        {
            var name = Modifier(kv.Key);
            return new (int Count, string Tone, string Text)[]
            {
                (kv.Value.HitsGained, Good, $"{name} turned {kv.Value.HitsGained} misses into hits."),
                (kv.Value.HitsAvoided, Good, $"{name} made {kv.Value.HitsAvoided} enemy attacks miss."),
                (kv.Value.HitsLost, Bad, $"{name} turned {kv.Value.HitsLost} hits into misses."),
                (kv.Value.HitsSuffered, Bad, $"{name} let {kv.Value.HitsSuffered} enemy attacks hit."),
            };
        }).OrderByDescending(s => s.Count).FirstOrDefault();
        return best.Count < 2 ? null : new("decisive_modifier", best.Tone, Math.Min(80, 45 + 5 * best.Count), best.Text);
    }

    /// <summary>"Overwatch never fired in 3 tries.", "Brace fired 2 of 3 times." From 2 prepared.</summary>
    private static Insight? PreparedReactions(Battle b)
    {
        int prepared = b.Stats.ReactionsPrepared, fired = b.Stats.ReactionsFired;
        if (prepared < 2) return null;
        var used = b.Abilities.Where(a => a.Activation == "prepared" && b.Used(a)).ToList();
        var name = used.Count == 1 ? used[0].Name : "Prepared reactions";
        if (fired == 0) return new("reactions_unused", Bad, Math.Min(70, 35 + 5 * prepared), $"{name} never fired in {prepared} tries.");
        return fired >= 2 && fired * 3 >= prepared * 2
            ? new("reactions_fired", Good, Math.Min(70, 35 + 5 * fired), $"{name} fired {fired} of {prepared} times.")
            : null;
    }

    /// <summary>"9 of 16 healing went over max HP." From 4, and a third of it.</summary>
    private static Insight? Overheal(Battle b)
    {
        int over = b.Stats.Overheal, all = b.Stats.HealingDone + over;
        return over < 4 || over * 3 < all ? null
            : new("overheal", Bad, 25 + Percent(over, all) * 4 / 10, $"{over} of {all} healing went over max HP.");
    }

    /// <summary>"8 of 20 damage was more than the targets had left." From 6, and a third of it.</summary>
    private static Insight? Overkill(Battle b)
    {
        int over = b.Stats.Overkill, all = b.Stats.DamageDealt + over;
        return over < 6 || over * 3 < all ? null
            : new("overkill", Neutral, 10 + Percent(over, all) * 4 / 10, $"{over} of {all} damage was more than the targets had left.");
    }

    /// <summary>"Hit 3 of 8; 5.1 expected. The dice, not the plan." From 6 rolls, and 1.5 hits off (I3).</summary>
    private static Insight? Luck(Battle b)
    {
        // Rounded as the report shows it, which also clears the noise of adding up chances.
        double off = Math.Round(b.Stats.Hits - b.Stats.ExpectedHits, 2);
        if (b.Stats.AttacksRolled < 6 || Math.Abs(off) < 1.5) return null;
        var expected = b.Stats.ExpectedHits.ToString("0.0", CultureInfo.InvariantCulture);
        return new("luck", Neutral, Math.Min(80, 40 + (int)(10 * Math.Abs(off))),
            $"Hit {b.Stats.Hits} of {b.Stats.AttacksRolled}; {expected} expected. {(off < 0 ? "The dice, not the plan." : "The dice helped.")}");
    }

    private static int Percent(int part, int whole) => whole <= 0 ? 0 : part * 100 / whole;

    /// <summary>"Cleave", "Cleave or Dash", "Cleave, Dash or Mend".</summary>
    private static string AnyOf(List<AbilityValues> abilities) => abilities.Count == 1
        ? abilities[0].Name
        : $"{string.Join(", ", abilities.SkipLast(1).Select(a => a.Name))} or {abilities[^1].Name}";

    private static string Modifier(string swing) => swing switch
    {
        BattleStats.HighGround => "High ground",
        BattleStats.Ambush => "Ambush",
        BattleStats.ChannelingSwing => "Channeling",
        BattleStats.ConditionsSwing => "Conditions",
        BattleStats.TraitsSwing => "Traits",
        BattleStats.Reaction => "Parry",
        _ => swing,
    };

    private static string Reason(WastedReason reason) => reason switch
    {
        WastedReason.TargetDefeated => "target already down",
        WastedReason.OutOfMeleeReach => "out of reach",
        WastedReason.OutOfRange => "out of range",
        WastedReason.NoLineOfSight => "no line of sight",
        WastedReason.NoTargets => "nobody in range",
        WastedReason.TargetHidden => "target hidden",
        WastedReason.NotChanneling => "not on a ley point",
        _ => (RulesWireMapping.ToWire(reason) ?? "").Replace('_', ' '),
    };
}
