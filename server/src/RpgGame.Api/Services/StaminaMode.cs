using RpgGame.Api.Contracts.Hub;
using RpgGame.Domain.Entities;
using RpgGame.Rules;

namespace RpgGame.Api.Services;

/// <summary>
/// The stamina prototype's switch in the Api (docs/roadmap/SPRINT_STAMINA_PROTOTYPE.md): which rules an encounter uses, and
/// the mode's wire shapes. Removing the prototype starts here.
/// </summary>
internal static class StaminaMode
{
    private static readonly RulesConfig On = RulesConfig.Default with { Stamina = StaminaRules.Default };

    public static RulesConfig Config(bool staminaRules) => staminaRules ? On : RulesConfig.Default;

    /// <summary>The queue the server fills in for a combatant nobody planned: Defend, or nothing (rest) with the stamina rules (T8).</summary>
    public static PlannedActionArray DefaultPlan(bool staminaRules) =>
        new(staminaRules ? [] : [new PlannedActionEntry("defend", null, null)]);

    public static StaminaRulesDto? RulesDto(RulesConfig config) => config.Stamina is { } r
        ? new StaminaRulesDto(r.AttackCost, r.Recovery, r.RecoveryPerAp, r.DebtLimit, r.BaseDefence, r.WindedDamage)
        : null;

    /// <summary>A combatant's stamina row; null with the mode off or for one without stamina values.</summary>
    /// <param name="stamina">Its stamina now; null = full.</param>
    public static CombatantStaminaDto? CombatantDto(CombatProfileValues? profile, int? stamina, RulesConfig config) =>
        config.Stamina is not null && profile?.Stamina is { } s
            ? new CombatantStaminaDto(stamina ?? s.Max, s.Max, s.Defence, s.Kind, s.DodgeCost, s.BlockValue, s.BlocksRanged,
                s.Poise, s.Armour, s.Impact)
            : null;

    /// <summary>An ability as this mode plays it: its stamina cost, and the conditions it gives up for impact (T3).</summary>
    public static AbilityDto Ability(AbilityDto dto, AbilityValues values, StaminaRules rules)
    {
        var ability = Abilities.AbilityMapping.ToRules(values);
        var description = dto.Description;
        if (ability.Stamina is { Impact: { } impact } own)
            description += $" Stamina rules: knocks out {impact} stamina{(own.SkipConditions is { Count: > 0 } ? " instead" : "")}.";
        return dto with
        {
            Description = description,
            AppliesConditions = dto.AppliesConditions?.Where(c => ability.Stamina?.Skips(c.Condition.Id) != true).ToList(),
            Stamina = new AbilityStaminaDto(StaminaMath.Cost(ability, rules),
                StaminaMath.IsWeaponAbility(ability), StaminaMath.IsWeaponAbility(ability) || ability.Move is not null,
                ability.Effects.OfType<RestoreStaminaEffect>().FirstOrDefault()?.Amount ?? 0),
        };
    }
}
