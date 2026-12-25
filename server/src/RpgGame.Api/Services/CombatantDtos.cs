using RpgGame.Rules;
using RpgGame.Api.CombatProfiles;
using RpgGame.Api.Conditions;
using RpgGame.Api.Contracts.CombatProfiles;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Domain.Entities;

namespace RpgGame.Api.Services;

/// <summary>Builds the combatant wire DTOs, including the combat profile fields the client shows.</summary>
internal static class CombatantDtos
{
    public static CombatantDto Combatant(EncounterCombatant c, int currentHp, bool hidden = false) => new(
        c.Id.ToString(),
        c.UserId,
        c.CharacterId?.ToString() ?? "",
        c.CharacterName,
        currentHp,
        CombatProfileMapping.MaxHp(c.Profile),
        c.CombatantType,
        c.IsAiControlled,
        c.Profile?.ProfileId ?? "",
        c.Profile?.ProfileName ?? "",
        CombatProfileMapping.MovementRange(c.Profile),
        CombatProfileMapping.MaxAp(c.Profile),
        Abilities(c.Profile),
        [],
        CombatProfileMapping.OpportunityAttacks(c.Profile),
        LeyAffinities(c.Profile),
        CombatProfileMapping.VisionRange(c.Profile),
        CombatProfileMapping.Perception(c.Profile),
        hidden,
        Traits(c.Profile));

    /// <param name="cooldowns">Abilities on cooldown at the start of the planning phase (3B.3); null = none.</param>
    /// <param name="conditions">Conditions at the start of the planning phase (3B.4); null = none.</param>
    /// <param name="position">Where it stands as the planning phase opens, and <paramref name="map"/> the battlefield: Channeling
    /// a ley cell there changes the round's budgets (3M.5, SPRINT_3M M16). Either null: no Channeling.</param>
    /// <param name="hidden">Hidden from its enemies (3C PR 4).</param>
    /// <param name="config">The encounter's rules; null = the default ones (no stamina).</param>
    /// <param name="stamina">Its stamina now, with the stamina rules; null = full.</param>
    public static PlanningCombatantDto Planning(
        EncounterCombatant c, int currentHp, CombatantStatus status = CombatantStatus.Standing, int bleedoutRoundsLeft = 0,
        IReadOnlyDictionary<string, int>? cooldowns = null, IReadOnlyList<ActiveConditionValues>? conditions = null,
        GridPosition? position = null, BattleMap? map = null, bool hidden = false, RulesConfig? config = null, int? stamina = null)
    {
        config ??= RulesConfig.Default;
        conditions ??= [];
        // Budgets and blocks for the round this planning phase opens (3B.4 PR 3, SPRINT_3B4 C6): worked out here
        // once, so the client shows and checks the server's numbers instead of recomputing them.
        var rulesProfile = CombatProfileMapping.ToRules(c.Profile, c.CombatantType);
        var rulesConditions = conditions.Select(ConditionMapping.ToRules).ToList();
        var budget = map is null || status != CombatantStatus.Standing
            ? rulesConditions
            : Channeling.WithBudget(rulesConditions, rulesProfile, position, map);
        return new(
        c.Id.ToString(),
        c.UserId,
        c.CharacterName,
        currentHp,
        CombatProfileMapping.MaxHp(c.Profile),
        status != CombatantStatus.Standing,
        c.CombatantType,
        c.IsAiControlled,
        c.Profile?.ProfileId ?? "",
        c.Profile?.ProfileName ?? "",
        ConditionMath.EffectiveMovementRange(rulesProfile, budget),
        ConditionMath.EffectiveMaxAp(rulesProfile, budget),
        RulesWireMapping.ToWire(status),
        bleedoutRoundsLeft,
        Abilities(c.Profile, config),
        cooldowns is null ? [] : new Dictionary<string, int>(cooldowns),
        conditions.Select(ActiveCondition).ToList(),
        CombatProfileMapping.MovementRange(c.Profile),
        CombatProfileMapping.MaxAp(c.Profile),
        Blocks(rulesConditions),
        CombatProfileMapping.OpportunityAttacks(c.Profile),
        LeyAffinities(c.Profile),
        CombatProfileMapping.VisionRange(c.Profile),
        CombatProfileMapping.Perception(c.Profile),
        Position: position is { } p ? new PositionDto(p.X, p.Y) : null,
        IsHidden: hidden,
        Traits: Traits(c.Profile),
        ApCosts: ApCosts(c.Profile),
        ChannelingPowerBonus: c.Profile?.ChannelingPowerBonus ?? 0,
        Stamina: StaminaMode.CombatantDto(c.Profile, stamina, config));
    }

    /// <summary>The trait hook's AP costs by wire type (SPRINT_H2_1 T6), or null when it has none.</summary>
    public static Dictionary<string, int>? ApCosts(CombatProfileValues? profile) =>
        profile?.ApCosts is { Count: > 0 } costs ? costs.ToDictionary(c => c.Type, c => c.Ap) : null;

    /// <summary>The combatant's class traits (H2.1, SPRINT_H2_1 T4), for tooltips; none on profile combatants and older rows.</summary>
    public static List<TraitDto> Traits(CombatProfileValues? profile) =>
        (profile?.Traits ?? []).Select(t => new TraitDto(t.Id, t.Name, t.Description)).ToList();

    /// <summary>The combatant's ley affinities (3M.5), for tooltips and the client's Channeling preview; none on older rows.</summary>
    public static List<LeyAffinityDto> LeyAffinities(CombatProfileValues? profile) =>
        (profile?.LeyAffinities ?? []).Select(a => new LeyAffinityDto(
            a.Id, a.Name, a.Description, Modifiers(a.PerPower), a.CooldownReduction, a.HealingDone)).ToList();

    /// <summary>What the conditions stop the combatant doing (3B.4 PR 3): "all" and/or "move", with the condition that does it.</summary>
    public static List<ConditionBlockDto> Blocks(IReadOnlyList<ActiveCondition> conditions)
    {
        var blocks = new List<ConditionBlockDto>();
        if (ConditionMath.BlockingCondition(conditions, BlockKind.All) is { } stun)
            blocks.Add(new ConditionBlockDto("all", stun.Id, stun.Definition.Name));
        if (ConditionMath.BlockingCondition(conditions, BlockKind.Move) is { } root)
            blocks.Add(new ConditionBlockDto("move", root.Id, root.Definition.Name));
        return blocks;
    }

    public static CombatProfileDto Profile(CombatProfileDefinition p) => new(
        p.Id, p.Name, p.Description, p.Side, p.MaxHp, p.MovementRange, p.Speed,
        p.MeleeAccuracy, p.RangedAccuracy, p.Dodge, p.BaseDamage, p.MaxAp,
        p.Abilities.Select(a => new CombatProfileAbilityDto(a.Id, a.Name, a.Description, a.ApCost, a.Cooldown)).ToList());

    /// <summary>A built profile (H2.1: a class's level-1 build) in the pick-list shape.</summary>
    public static CombatProfileDto Profile(CombatProfileValues v, string description) => new(
        v.ProfileId, v.ProfileName, description, "party", v.MaxHp, v.MovementRange, v.Speed,
        v.MeleeAccuracy, v.RangedAccuracy, v.Dodge, v.BaseDamage, CombatProfileMapping.MaxAp(v),
        (v.Abilities ?? []).Select(a => new CombatProfileAbilityDto(a.Id, a.Name, a.Description, a.ApCost, a.Cooldown)).ToList());

    /// <summary>The loadout stored on the combatant (3B.3); rows from before 3B.3 have none.</summary>
    public static List<AbilityDto> Abilities(CombatProfileValues? profile, RulesConfig? config = null) =>
        (profile?.Abilities ?? []).Select(a => config?.Stamina is { } rules ? StaminaMode.Ability(Ability(a), a, rules) : Ability(a)).ToList();

    public static AbilityDto Ability(AbilityValues a) => new(
        a.Id, a.Name, a.Description, a.ApCost, a.Cooldown, a.Tags,
        new AbilityTargetingDto(a.Target.Kind, a.Target.Filter, a.Target.Range, a.Target.Count, a.Target.IncludeSelf),
        a.Effects.FirstOrDefault(e => e.Kind == "move") is { } move
            ? new AbilityMoveDto(move.To ?? "cell", move.MaxCells, move.UsesMovementBudget)
            : null,
        a.Effects.Where(e => e.Kind == "apply_condition" && e.Condition is not null)
            .Select(e => new AbilityConditionDto(Condition(e.Condition!), e.Duration, e.RequiresHit)).ToList(),
        a.Activation,
        a.Trigger is { } t ? new AbilityTriggerDto(t.Kind, t.Range, t.AttackKind, TriggerDescription(t)) : null,
        a.Channeled is { } ch ? new AbilityChanneledDto(ch.MinPower, ch.Aspect, ChanneledDescription(ch),
            ch.Effects.Where(e => e.Kind == "apply_condition" && e.Condition is not null)
                .Select(e => new AbilityConditionDto(Condition(e.Condition!), e.Duration, e.RequiresHit)).ToList()) : null,
        a.RequiresChanneling);

    /// <summary>
    /// What an ability's channeled effects do, in words, for tooltips (3M.5): "On flame ley energy of power 3+: Burning until the
    /// end of the round after next".
    /// </summary>
    public static string ChanneledDescription(AbilityChanneledValues ch)
    {
        var where = ch.Aspect is { } aspect ? $"On {aspect} ley energy of power {ch.MinPower}+" : $"On ley energy of power {ch.MinPower}+";
        var parts = ch.Effects.Select(e => e.Kind switch
        {
            "apply_condition" when e.Condition is { } c => $"{c.Name} {ResolutionFeedFormatter.Duration(e.Duration)}",
            "attack" => $"{(e.Damage?.Die is null or "weapon" ? "weapon" : e.Damage.Die)}{(e.Damage?.Bonus is > 0 ? $" + {e.Damage.Bonus}" : "")} damage",
            "heal" => $"heals {e.Amount?.Die}{(e.Amount?.Bonus is > 0 ? $" + {e.Amount.Bonus}" : "")}",
            _ => e.Kind,
        });
        return $"{where}: {string.Join(", ", parts)}";
    }

    /// <summary>A prepared ability's trigger in words, for tooltips (3B.6): "Reacts when an enemy steps into reach".</summary>
    public static string TriggerDescription(AbilityTriggerValues t) => t.Kind switch
    {
        "enemy_enters_reach" => "Reacts when an enemy steps into reach",
        "enemy_moves_within" => $"Reacts when an enemy moves within {t.Range} {(t.Range == 1 ? "cell" : "cells")}",
        "attacked" => t.AttackKind is { } kind ? $"Reacts when you're the target of a {kind} attack" : "Reacts when you're attacked",
        "ally_attacked" => $"Reacts when an ally within {t.Range ?? 1} {(t.Range is null or 1 ? "cell" : "cells")} is attacked",
        _ => "Reacts to a trigger",
    };

    public static ActiveConditionDto ActiveCondition(ActiveConditionValues a) =>
        new(Condition(a.Condition), a.RoundsLeft, a.SourceId);

    public static ConditionDto Condition(ConditionValues c) => new(
        c.Id, c.Name, c.Description, c.Harmful, c.Tags, Modifiers(c.Modifiers));

    public static ConditionModifiersDto Modifiers(ModifierValues m) => new(
        m.Accuracy, m.Dodge, m.AttackKind, m.DamageDealt,
        m.DamageTaken is { } t ? new ConditionDamageTakenDto(t.Percent, t.Flat, t.Tags) : null,
        m.Movement, m.Ap,
        m.Periodic is { } p ? new ConditionPeriodicDto(p.Kind, p.Die, p.Bonus) : null,
        m.Blocks);
}
