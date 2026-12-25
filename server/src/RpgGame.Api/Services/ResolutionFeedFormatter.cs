using RpgGame.Rules;

namespace RpgGame.Api.Services;

/// <summary>
/// Feed text for resolution results. Presentation, so it lives in the Api layer rather than
/// in RpgGame.Rules. These strings reach players verbatim; the client adds its own
/// "X moves to (x, y)" / "X stays put" line for movements.
/// </summary>
internal static class ResolutionFeedFormatter
{
    /// <param name="abilityName">The ability's name when an ability made the attack (3B.3).</param>
    public static string Attack(AttackOutcome attack, string attackerName, string targetName, string? abilityName = null)
    {
        if (abilityName is not null) return AbilityAttack(attack, attackerName, targetName, abilityName);

        bool ranged = attack.AttackType == ActionType.RangedAttack;
        string attackVerb = ranged ? "shoots at" : "strikes";
        string missVerb = ranged ? "shoots at" : "swings at";

        if (attack.Wasted)
            return $"{attackerName}'s attack on {targetName} fails — {WastedReasonText(attack.WastedReason)}";
        if (attack.Defended != DefenceResult.None)
            return Defended(attack, AttackerPhrase(attack, attackerName, null), targetName);
        targetName += HighGroundSuffix(attack);
        if (!attack.Hit)
            return $"{attackerName} {missVerb} {targetName} and misses";
        if (attack.FinishingBlow)
            return $"{attackerName} {attackVerb} {targetName} — finished off!";
        var damage = $"{attack.Damage} damage{ConditionSuffix(attack)}{ChannelingSuffix(attack)}{TraitSuffix(attack)}{AmbushSuffix(attack)}{StaminaSuffix(attack)}";
        if (attack.TargetStatus == CombatantStatus.Downed)
            return $"{attackerName} {attackVerb} {targetName} for {damage} — goes down!";
        if (attack.TargetDefeated)
            return $"{attackerName} {attackVerb} {targetName} for {damage} — defeated!";
        return $"{attackerName} {attackVerb} {targetName} for {damage} (HP: {attack.TargetHpBefore} → {attack.TargetHpAfter})";
    }

    /// <summary>
    /// A reaction (3B.6): "Goblin's opportunity attack on Mira hits for 4 damage (HP: 12 → 8)", "… misses",
    /// "… — goes down!", "… — defeated!". A prepared reaction reads like an ability attack, named after its ability:
    /// "Brakka's Brace hits Goblin for 6 damage (HP: 10 → 4)". An attack trigger (3B.6 PR 3) makes no attack of its own:
    /// "Kestrel parries (+4 Dodge)", "Brakka intercepts Goblin's attack on Mira".
    /// </summary>
    /// <param name="interceptedFromName">Intercept: the name of the ally the attack was meant for.</param>
    public static string Reaction(
        ReactionOutcome reaction, string reactorName, string triggerName, string? abilityName, string? interceptedFromName = null)
    {
        if (reaction.InterceptedFromId is not null)
            return $"{reactorName} intercepts {triggerName}'s attack on {interceptedFromName}";
        if (reaction.ReactionDodge != 0)
            return $"{reactorName} parries (+{reaction.ReactionDodge} Dodge)";
        if (reaction.Attack is not { } attack) return $"{reactorName}'s {abilityName} fires";
        // A prepared reaction reads like an ability attack: "Brakka's Brace hits Goblin for 6 damage (HP: 10 → 4)".
        if (reaction.Kind == ReactionKind.Prepared) return AbilityAttack(attack, reactorName, triggerName, abilityName ?? "reaction");
        var who = $"{reactorName}'s opportunity attack on {triggerName}{HighGroundSuffix(attack)}";
        if (attack.Wasted) return $"{who} fails — {WastedReasonText(attack.WastedReason)}";
        if (attack.Defended != DefenceResult.None) return Defended(attack, $"{reactorName}'s opportunity attack", triggerName);
        if (!attack.Hit) return $"{who} misses";
        var damage = $"{attack.Damage} damage{ConditionSuffix(attack)}{ChannelingSuffix(attack)}{TraitSuffix(attack)}{AmbushSuffix(attack)}{StaminaSuffix(attack)}";
        if (attack.TargetStatus == CombatantStatus.Downed) return $"{who} hits for {damage} — goes down!";
        if (attack.TargetDefeated) return $"{who} hits for {damage} — defeated!";
        return $"{who} hits for {damage} (HP: {attack.TargetHpBefore} → {attack.TargetHpAfter})";
    }

    /// <summary>How a fogged feed names a combatant the viewer didn't see (3C PR 2, SPRINT_3C V7).</summary>
    public const string UnseenEnemy = "an unseen enemy";

    /// <summary>
    /// An attack on someone the viewer sees by someone they don't (3C PR 2): "An unseen enemy hits Mira for 4 damage (HP:
    /// 12 → 8)", "An unseen enemy misses Mira", "… — goes down!", "… — defeated!", "… — finished off!". The attacker's
    /// ability and bonuses would give it away, so they're left out. Used for reactions too.
    /// </summary>
    public static string UnseenAttack(AttackOutcome attack, string targetName)
    {
        const string who = "An unseen enemy";
        if (attack.Defended != DefenceResult.None) return Defended(attack, $"{who}'s attack", targetName);
        if (!attack.Hit) return $"{who} misses {targetName}";
        if (attack.FinishingBlow) return $"{who} hits {targetName} — finished off!";
        if (attack.TargetStatus == CombatantStatus.Downed) return $"{who} hits {targetName} for {attack.Damage} damage — goes down!";
        if (attack.TargetDefeated) return $"{who} hits {targetName} for {attack.Damage} damage — defeated!";
        return $"{who} hits {targetName} for {attack.Damage} damage (HP: {attack.TargetHpBefore} → {attack.TargetHpAfter})";
    }

    /// <summary>
    /// An attack into the fog (3C PR 2): the viewer sees the attacker but not the target, so only hit or miss. "Kestrel's
    /// shot at an unseen enemy hits", "Brakka's attack at an unseen enemy misses", "Kestrel's Twin Shot at an unseen enemy
    /// fails — no line of sight".
    /// </summary>
    /// <param name="who">Who attacked and how, from <see cref="AttackerPhrase"/>: "Kestrel's shot".</param>
    public static string AttackIntoFog(AttackOutcome attack, string who) =>
        attack.Wasted ? $"{who} at {UnseenEnemy} fails — {WastedReasonText(attack.WastedReason)}"
        : attack.Hit ? $"{who} at {UnseenEnemy} hits"
        : $"{who} at {UnseenEnemy} misses";

    /// <summary>"Kestrel's Twin Shot" (an ability), "Kestrel's shot" (ranged), "Brakka's attack" (melee): for <see cref="AttackIntoFog"/>.</summary>
    public static string AttackerPhrase(AttackOutcome attack, string attackerName, string? abilityName) =>
        abilityName is not null ? $"{attackerName}'s {abilityName}"
        : attack.AttackType == ActionType.RangedAttack ? $"{attackerName}'s shot"
        : $"{attackerName}'s attack";

    /// <summary>A heal on someone the viewer sees by someone they don't (3C PR 2): "Goblin is healed for 5 (HP: 3 → 8)".</summary>
    public static string UnseenHeal(HealOutcome heal, string targetName)
    {
        var hp = $"(HP: {heal.TargetHpBefore} → {heal.TargetHpAfter})";
        if (heal.Revived) return $"{targetName} is healed for {heal.Amount} {hp} — back on their feet!";
        return $"{targetName} is healed for {heal.Amount} {hp}";
    }

    /// <summary>A heal on someone the viewer doesn't see (3C PR 2): "Shaman's Mend heals someone out of sight".</summary>
    public static string HealIntoFog(HealOutcome heal, string healerName, string abilityName) => heal.Wasted
        ? $"{healerName}'s {abilityName} on someone out of sight fails — {WastedReasonText(heal.WastedReason)}"
        : $"{healerName}'s {abilityName} heals someone out of sight";

    /// <summary>
    /// A Call Out, as allies hear it (3C.2, SPRINT_3C S2): "Kestrel calls out: Goblin Archer at (14, 3), Ogre (down) at
    /// (12, 6)", or "Kestrel calls out: no enemies in sight".
    /// </summary>
    public static string CallOut(string callerName, IEnumerable<(string Name, GridPosition Cell, CombatantStatus Status)> reported)
    {
        var parts = reported.Select(r =>
            $"{r.Name}{(r.Status == CombatantStatus.Standing ? "" : " (down)")} at ({r.Cell.X}, {r.Cell.Y})").ToList();
        return parts.Count == 0 ? $"{callerName} calls out: no enemies in sight" : $"{callerName} calls out: {string.Join(", ", parts)}";
    }

    /// <summary>An enemy's Call Out, as the other side hears it (3C.2, SPRINT_3C S2): "Kestrel shouts a warning".</summary>
    public static string ShoutsAWarning(string callerName) => $"{callerName} shouts a warning";

    /// <summary>Hide worked (3C PR 4): "Kestrel hides".</summary>
    public static string Hides(string name) => $"{name} hides";

    /// <summary>Hide failed (3C PR 4): "Kestrel can't hide — Goblin is watching", or "— someone is watching" for an unknown enemy.</summary>
    public static string CantHide(string name, string? seenByName) =>
        $"{name} can't hide — {seenByName ?? "someone"} is watching";

    /// <summary>An Escape (SPRINT_H2_2 E8): "Goblin escapes off the map", "Kestrel can't escape — knocked down first".</summary>
    public static string Escape(EscapeOutcome escape, string name) => escape.Success
        ? $"{name} escapes off the map"
        : $"{name} can't escape — {WastedReasonText(escape.WastedReason)}";

    /// <summary>A Hidden combatant gives itself away (3C PR 4): "Goblin Lurker springs from hiding!".</summary>
    public static string SpringsFromHiding(string name) => $"{name} springs from hiding!";

    /// <summary>
    /// A spot (3C PR 4): "Kestrel spots Goblin Lurker! (d20 12 + 3 = 15)", "Mira spots Goblin Lurker! (right next to it)",
    /// "Goblin Lurker has been spotted!" when the viewer doesn't know who spotted it.
    /// </summary>
    public static string Spotted(SpotOutcome spot, string? spotterName, string hiddenName) =>
        spotterName is null ? $"{hiddenName} has been spotted!"
        : spot.Automatic ? $"{spotterName} spots {hiddenName}! (right next to it)"
        : $"{spotterName} spots {hiddenName}! (d20 {spot.D20} + {spot.Perception} = {spot.Total})";

    /// <summary>A prepared reaction starts watching (3B.6): "Brakka prepares Brace".</summary>
    public static string Watching(string combatantName, string abilityName) => $"{combatantName} prepares {abilityName}";

    /// <summary>End of round, a prepared reaction that never fired (3B.6): "Brakka's Brace goes unused".</summary>
    public static string UnusedReaction(string combatantName, string abilityName) => $"{combatantName}'s {abilityName} goes unused";

    /// <summary>
    /// An attack made by an ability (3B.3), named after it: "Brakka's Power Strike hits Goblin for 9 damage".
    /// A bonus for moving first shows after the damage: "for 8 damage (+3 from moving)".
    /// </summary>
    private static string AbilityAttack(AttackOutcome attack, string attackerName, string targetName, string abilityName)
    {
        var who = $"{attackerName}'s {abilityName}";
        var damage = (attack.MoveBonus > 0 ? $"{attack.Damage} damage (+{attack.MoveBonus} from moving)" : $"{attack.Damage} damage")
            + ConditionSuffix(attack) + ChannelingSuffix(attack) + TraitSuffix(attack) + AmbushSuffix(attack) + StaminaSuffix(attack);
        if (attack.Wasted)
            return $"{who} on {targetName} fails — {WastedReasonText(attack.WastedReason)}";
        if (attack.Defended != DefenceResult.None) return Defended(attack, who, targetName);
        targetName += HighGroundSuffix(attack);
        if (!attack.Hit)
            return $"{who} misses {targetName}";
        if (attack.FinishingBlow)
            return $"{who} hits {targetName} — finished off!";
        if (attack.TargetStatus == CombatantStatus.Downed)
            return $"{who} hits {targetName} for {damage} — goes down!";
        if (attack.TargetDefeated)
            return $"{who} hits {targetName} for {damage} — defeated!";
        return $"{who} hits {targetName} for {damage} (HP: {attack.TargetHpBefore} → {attack.TargetHpAfter})";
    }

    /// <summary>
    /// How much conditions changed a hit (3B.4): " (+2 from conditions)" / " (-4 from conditions)", or nothing.
    /// Empty when they changed nothing, so every line from before 3B.4 reads exactly as it did.
    /// </summary>
    private static string ConditionSuffix(AttackOutcome attack) =>
        attack.ConditionDamage == 0 || !attack.Hit || attack.FinishingBlow ? ""
        : attack.ConditionDamage > 0 ? $" (+{attack.ConditionDamage} from conditions)"
        : $" ({attack.ConditionDamage} from conditions)";

    /// <summary>
    /// The high-ground hit bonus (3M.4, SPRINT_3M M22), after the target's name on a hit or a miss (it's part of the roll):
    /// "Goblin strikes Mira (+2 high ground) for 4 damage". Nothing when there's none, so every older line reads as it did.
    /// The ambush bonus (3C PR 4) and the attacker's always-on traits (H2.1: "(+1 Sentinel)") go here too.
    /// </summary>
    private static string HighGroundSuffix(AttackOutcome attack) =>
        (attack.Roll is { HeightAccuracy: > 0 } roll ? $" (+{roll.HeightAccuracy} high ground)" : "")
        + (attack.Roll is { AmbushAccuracy: > 0 } ambush ? $" (+{ambush.AmbushAccuracy} ambush)" : "") // 3C PR 4, SPRINT_3C H6
        + (attack.Roll is { TraitAccuracy: not 0 } trait ? $" ({trait.TraitAccuracy:+#;-#} {trait.TraitAccuracyName})" : ""); // H2.1 T4

    /// <summary>
    /// How much Channeling changed a hit (3M.5, SPRINT_3M M18 (d)): " (+3 channeling)", or nothing when it changed nothing,
    /// so every line from before 3M.5 reads exactly as it did. Not part of the conditions suffix.
    /// </summary>
    private static string ChannelingSuffix(AttackOutcome attack) =>
        attack.ChannelingDamage == 0 || !attack.Hit || attack.FinishingBlow ? ""
        : $" ({attack.ChannelingDamage:+#;-#} channeling)";

    /// <summary>
    /// How much always-on traits changed a hit (H2.1, SPRINT_H2_1 T4), named: " (-1 Last Stand)", " (+3 traits)" for several.
    /// Nothing when they changed nothing, so every older line reads exactly as it did.
    /// </summary>
    private static string TraitSuffix(AttackOutcome attack) =>
        attack.TraitDamage == 0 || !attack.Hit || attack.FinishingBlow ? ""
        : $" ({attack.TraitDamage:+#;-#} {attack.TraitDamageName ?? "traits"})";

    /// <summary>
    /// Extra damage for attacking from hiding (H2.1, SPRINT_H2_1 T8: Ambusher): " (+2 ambush)" after the damage. Nothing
    /// without it, so every older line reads as it did.
    /// </summary>
    private static string AmbushSuffix(AttackOutcome attack) =>
        attack.AmbushDamage == 0 || !attack.Hit || attack.FinishingBlow ? "" : $" (+{attack.AmbushDamage} ambush)";

    // ----- Stamina rules (docs/roadmap/SPRINT_STAMINA_PROTOTYPE.md P6) -----

    /// <summary>" (+4 winded), −2 stamina" after a hit's damage; nothing without the stamina rules.</summary>
    private static string StaminaSuffix(AttackOutcome attack) =>
        (attack.WindedDamage > 0 ? $" (+{attack.WindedDamage} winded)" : "")
        + (attack.StaminaDamage > 0 ? $", −{attack.StaminaDamage} stamina" : "");

    /// <summary>
    /// A dodged or blocked attack: "Kestrel dodges Goblin's attack (−2 stamina)", "Goblin's attack on Bram is blocked: 1
    /// damage, −1 stamina (HP: 12 → 11)", "… no damage, −1 stamina".
    /// </summary>
    /// <param name="who">Whose attack it was: "Goblin's Power Strike".</param>
    private static string Defended(AttackOutcome attack, string who, string targetName)
    {
        if (attack.Defended == DefenceResult.Dodged)
            return $"{targetName} dodges {(who.StartsWith("An ") ? "an " + who[3..] : who)} (−{attack.StaminaDamage} stamina)";
        var line = $"{who} on {targetName} is blocked: {(attack.Damage == 0 ? "no" : attack.Damage)} damage, −{attack.StaminaDamage} stamina";
        return attack.TargetStatus == CombatantStatus.Downed ? $"{line} — goes down!"
            : attack.TargetDefeated ? $"{line} — defeated!"
            : attack.Damage == 0 ? line
            : $"{line} (HP: {attack.TargetHpBefore} → {attack.TargetHpAfter})";
    }

    /// <summary>"Goblin is Winded", "Goblin is Staggered and loses its next action"; null when it still has stamina.</summary>
    public static string? StaminaChange(StaminaChange change, string name) =>
        change.Staggered ? $"{name} is Staggered and loses their next action this round"
        : change.Winded ? $"{name} is Winded"
        : null;

    /// <summary>An action a Winded or Staggered combatant couldn't take.</summary>
    public static string TooTired(string reason, string name) =>
        reason == StaminaMath.StaggeredId ? $"{name} is Staggered and loses an action" : $"{name} is Winded and can't attack";

    /// <summary>End of round: "Bram recovers 6 stamina".</summary>
    public static string StaminaRecovered(string name, int amount) => $"{name} recovers {amount} stamina";

    /// <summary>
    /// One condition on one target (3B.4): "Kestrel's Mark: Goblin is Marked until the end of next round",
    /// "Brakka is Guarded until the end of the round" (Defend), a refresh, a resist or why it failed.
    /// </summary>
    /// <param name="abilityName">The ability's name, or null for Defend's Guarded.</param>
    public static string Condition(
        ConditionOutcome condition, string sourceName, string targetName, string conditionName, string? abilityName)
    {
        var who = abilityName is null ? "" : $"{sourceName}'s {abilityName}: ";
        return condition.Result switch
        {
            ConditionResultKind.Applied => $"{who}{targetName} is {conditionName} {Duration(condition.RoundsLeft)}",
            ConditionResultKind.Refreshed => $"{who}{targetName} is still {conditionName}, now {Duration(condition.RoundsLeft)}",
            ConditionResultKind.Resisted => $"{targetName} resists {conditionName}",
            _ when condition.WastedReason == WastedReason.Missed =>
                $"{who}{targetName} isn't {conditionName} — the attack missed",
            _ => $"{(abilityName is null ? sourceName : $"{sourceName}'s {abilityName}")} on {targetName} fails — {WastedReasonText(condition.WastedReason)}",
        };
    }

    /// <summary>
    /// End-of-round periodic damage or healing (3B.4 PR 2): "Goblin takes 3 damage from Burning", "Mira heals 2
    /// from Regenerating". A combatant's effects are netted together, so only its <paramref name="last"/> line
    /// shows the HP afterwards, or that it fell (in the same words as a tick: goes down / defeated).
    /// </summary>
    public static string Periodic(PeriodicOutcome periodic, string name, string conditionName, bool last)
    {
        var line = periodic.Kind == PeriodicKind.Heal
            ? $"{name} heals {periodic.Amount} from {conditionName}"
            : $"{name} takes {periodic.Amount} damage from {conditionName}"
              + (periodic.ConditionDamage > 0 ? $" (+{periodic.ConditionDamage} from conditions)"
                 : periodic.ConditionDamage < 0 ? $" ({periodic.ConditionDamage} from conditions)" : "");
        if (!last) return line;
        if (periodic.Fell)
            return periodic.Status == CombatantStatus.Downed ? $"{line} — goes down!" : $"{line} — defeated!";
        return $"{line} (HP: {periodic.HpBefore} → {periodic.HpAfter})";
    }

    /// <summary>
    /// An action a condition stopped (3B.4 PR 3): "Brakka is Stunned and can't act", "Goblin is Rooted and can't move".
    /// </summary>
    public static string Blocked(BlockKind block, string combatantName, string conditionName) => block == BlockKind.All
        ? $"{combatantName} is {conditionName} and can't act"
        : $"{combatantName} is {conditionName} and can't move";

    /// <summary>End-of-round line for a condition that ran out (3B.4).</summary>
    public static string ConditionExpired(string combatantName, string conditionName) =>
        $"{combatantName} is no longer {conditionName}";

    /// <summary>
    /// How long a condition lasts, in words (SPRINT_3B4 C5): players never see the number. 0 = until the
    /// end of the round, 1 = until the end of next round, N = for N more rounds.
    /// </summary>
    public static string Duration(int roundsLeft) => roundsLeft switch
    {
        <= 0 => "until the end of the round",
        1 => "until the end of next round",
        _ => $"for {roundsLeft} more rounds",
    };

    /// <summary>
    /// One ability activation (3B.3): "Brakka uses Power Strike on Goblin", or why it was refused.
    /// The attacks it made have their own lines.
    /// </summary>
    public static string AbilityUse(AbilityUse use, string combatantName, string abilityName, IReadOnlyList<string> targetNames) =>
        use.WastedReason == WastedReason.NotChanneling
            ? $"{combatantName} uses {abilityName}, but isn't on a ley point"
            // A Hide that didn't work (3C PR 4) is used all the same; its own line says who saw.
            : use.WastedReason == WastedReason.Seen
            ? $"{combatantName} uses {abilityName}"
            : use.WastedReason == WastedReason.NoTargets
            ? $"{combatantName} uses {abilityName} — {WastedReasonText(use.WastedReason)}"
            : use.Wasted
            ? $"{combatantName} can't use {abilityName} — {WastedReasonText(use.WastedReason)}"
            // Hold Fast (SPRINT_STAMINA_PROTOTYPE E1).
            : use.StaminaRestored is { } restored
            ? $"{combatantName} uses {abilityName}{(restored > 0 ? $" and regains {restored} stamina" : "")} (can't be Staggered this round)"
            : targetNames.Count == 0
                ? $"{combatantName} uses {abilityName}"
                : $"{combatantName} uses {abilityName} on {string.Join(", ", targetNames)}";

    /// <summary>
    /// One heal (3B.3): "Mira's Mend heals Brakka for 6 (HP: 0 → 6) — back on their feet!". HP is
    /// shown after netting with the tick's damage and the max-HP cap.
    /// </summary>
    public static string Heal(HealOutcome heal, string healerName, string targetName, string abilityName)
    {
        var who = $"{healerName}'s {abilityName}";
        if (heal.Wasted)
            return $"{who} on {targetName} fails — {WastedReasonText(heal.WastedReason)}";
        if (heal.TargetStatus == CombatantStatus.Dead)
            return $"{who} on {targetName} comes too late";
        var hp = $"(HP: {heal.TargetHpBefore} → {heal.TargetHpAfter})";
        // A Mender's bonus (3M.5): "for 7 (+2 channeling)"; nothing when there's none, so older lines are unchanged.
        var amount = heal.ChannelingHealing == 0 ? $"{heal.Amount}" : $"{heal.Amount} ({heal.ChannelingHealing:+#;-#} channeling)";
        if (heal.Revived)
            return $"{who} heals {targetName} for {amount} {hp} — back on their feet!";
        if (heal.TargetStatus != CombatantStatus.Standing)
            return $"{who} heals {targetName} for {amount} {hp}, but they stay down";
        return $"{who} heals {targetName} for {amount} {hp}";
    }

    /// <param name="targetName">Stabilize: the target's name.</param>
    public static string Effect(EffectOutcome effect, string combatantName, string targetName = "") => effect.Type switch
    {
        EffectType.Defend => $"{combatantName} holds position",
        EffectType.Stabilize when effect.Wasted => $"{combatantName}'s stabilize on {targetName} fails — {WastedReasonText(effect.WastedReason)}",
        EffectType.Stabilize => $"{combatantName} stabilizes {targetName}",
        _ => throw new ArgumentOutOfRangeException(nameof(effect), effect.Type, null),
    };

    /// <summary>End-of-round bleedout line (3B.5).</summary>
    public static string Bleedout(BleedoutOutcome bleedout, string name) => bleedout.Died
        ? $"{name} bleeds out"
        : $"{name} is bleeding out — {bleedout.RoundsLeft} {(bleedout.RoundsLeft == 1 ? "round" : "rounds")} left";

    private static string WastedReasonText(WastedReason reason) => reason switch
    {
        WastedReason.TargetDefeated => "target already defeated",
        WastedReason.OutOfMeleeReach => "target out of melee range",
        WastedReason.InvalidTarget => "invalid target",
        WastedReason.TargetNotDowned => "target isn't bleeding out",
        WastedReason.OutOfRange => "target out of range",
        WastedReason.OnCooldown => "still on cooldown",
        WastedReason.NotInLoadout => "doesn't have that ability",
        WastedReason.InvalidTargetType => "can't target that combatant",
        WastedReason.NoTargets => "no targets in range",
        WastedReason.Missed => "the attack missed",
        WastedReason.NoLineOfSight => "no line of sight",
        WastedReason.NotChanneling => "not on a ley point",
        WastedReason.TargetHidden => "the target has vanished from sight",
        WastedReason.Seen => "an enemy can see them",
        WastedReason.TargetEscaped => "the target got away",
        WastedReason.Fell => "knocked down first",
        WastedReason.NotOnEdge => "not at the map's edge",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };
}
