namespace RpgGame.Rules;

/// <summary>
/// The stamina rules mode (docs/roadmap/SPRINT_STAMINA_PROTOTYPE.md T1): its shared numbers. On when
/// <see cref="RulesConfig.Stamina"/> is set; with it null nothing in the engine changes.
/// </summary>
public sealed record StaminaRules
{
    public static StaminaRules Default { get; } = new();

    /// <summary>Stamina for a basic attack or an opportunity attack (T3). Weapon abilities scale from it by AP.</summary>
    public int AttackCost { get; init; } = 3;

    /// <summary>Stamina for an ability that only moves its user (Dash).</summary>
    public int MoveAbilityCost { get; init; } = 2;

    /// <summary>Stamina back at the end of every round (T4).</summary>
    public int Recovery { get; init; } = 2;

    /// <summary>Stamina back at the end of the round for each AP not spent on moving or attacking.</summary>
    public int RecoveryPerAp { get; init; } = 2;

    /// <summary>How far below 0 stamina can go.</summary>
    public int DebtLimit { get; init; } = 6;

    /// <summary>An attack totalling less than this misses by itself; it's also the defence of someone who can't defend (T6).</summary>
    public int BaseDefence { get; init; } = 8;

    /// <summary>Extra damage of a hit on a Winded target (T5).</summary>
    public int WindedDamage { get; init; } = 4;

    /// <summary>Impact of an attacker with no <see cref="StaminaProfile"/>.</summary>
    public int DefaultImpact { get; init; } = 2;
}

/// <summary>How a combatant defends itself (T7).</summary>
public enum DefenceKind
{
    /// <summary>Avoids the attack entirely for a flat cost. Not while Rooted.</summary>
    Dodge,
    /// <summary>Takes less damage, for the attack's impact less poise. Not against spells, nor arrows without a shield.</summary>
    Block,
}

/// <summary>
/// A combatant's stamina values (T2). A combatant without one is outside the stamina rules: it never tires and is hit by its
/// plain <see cref="CombatProfile.Dodge"/>.
/// </summary>
/// <param name="Defence">Replaces <see cref="CombatProfile.Dodge"/>: an attack at or over it is a clean hit.</param>
/// <param name="DodgeCost">Stamina each dodge costs.</param>
/// <param name="BlockValue">Damage a block takes off.</param>
/// <param name="BlocksRanged">The block also works against ranged attacks (a shield).</param>
/// <param name="Poise">Taken off the impact of attacks on it.</param>
/// <param name="Armour">Taken off the damage of attacks on it, spells aside.</param>
/// <param name="Impact">Stamina its weapon attacks knock out of whoever they hit.</param>
public sealed record StaminaProfile(
    int Max,
    int Defence,
    DefenceKind Kind = DefenceKind.Dodge,
    int DodgeCost = 2,
    int BlockValue = 0,
    bool BlocksRanged = false,
    int Poise = 0,
    int Armour = 0,
    int Impact = 2);

/// <summary>An ability's own stamina values, read only in the stamina mode (T3); null = worked out by <see cref="StaminaMath"/>.</summary>
/// <param name="SkipConditions">Conditions it doesn't apply in this mode (Shield Bash hits stamina instead of Stunning).</param>
public sealed record AbilityStamina(int? Cost = null, int? Impact = null, IReadOnlyList<string>? SkipConditions = null)
{
    public bool Skips(string conditionId) => SkipConditions?.Contains(conditionId) == true;

    public bool Equals(AbilityStamina? other) =>
        other is not null && Cost == other.Cost && Impact == other.Impact
        && (SkipConditions ?? []).SequenceEqual(other.SkipConditions ?? []);

    public override int GetHashCode() => HashCode.Combine(Cost, Impact, SkipConditions?.Count ?? 0);
}

/// <summary>What the target's defence did to an attack (T6).</summary>
public enum DefenceResult
{
    /// <summary>Nothing: a clean hit, or a miss that needed no defending.</summary>
    None,
    Dodged,
    Blocked,
}

/// <summary>A combatant whose stamina changed during a tick, or who became Winded or Staggered in it.</summary>
/// <param name="Winded">Its stamina went from above 0 to 0 or less this tick.</param>
/// <param name="Staggered">A blow did that: it also loses its next queued action this round (T5).</param>
public sealed record StaminaChange(string CombatantId, int Before, int After, bool Winded = false, bool Staggered = false);

/// <summary>Stamina a combatant got back at the end of the round (T4).</summary>
public sealed record StaminaRecovered(string CombatantId, int Amount, int After);

/// <summary>What actions cost in stamina, and which of them count as effort (T3, T4). Pure.</summary>
public static class StaminaMath
{
    /// <summary><see cref="BlockedAction.ConditionId"/> of an attack its user was too tired to make.</summary>
    public const string WindedId = "winded";

    /// <summary><see cref="BlockedAction.ConditionId"/> of the action a Staggered combatant lost.</summary>
    public const string StaggeredId = "staggered";

    public static bool IsSpell(AbilityDefinition? ability) => ability?.Tags.Contains("spell") == true;

    /// <summary>An ability that attacks with a weapon: it rolls to hit and isn't a spell.</summary>
    public static bool IsWeaponAbility(AbilityDefinition ability) =>
        !IsSpell(ability) && ability.Effects.OfType<AttackEffect>().Any(e => e.Roll != AttackKind.None);

    /// <summary>A basic attack or a weapon ability: what a Winded combatant can't do.</summary>
    public static bool IsAttack(PlannedAction action, CombatProfile profile) =>
        action.Type is ActionType.MeleeAttack or ActionType.RangedAttack
        || (action.Type == ActionType.Ability && profile.FindAbility(action.AbilityId) is { } ability && IsWeaponAbility(ability));

    /// <summary>Moving or attacking: AP spent on it brings no stamina back.</summary>
    public static bool IsEffort(PlannedAction action, CombatProfile profile) =>
        action.Type is ActionType.Move or ActionType.Disengage
        || IsAttack(action, profile)
        || (action.Type == ActionType.Ability && profile.FindAbility(action.AbilityId)?.Move is not null);

    /// <summary>
    /// Stamina an ability costs: its own value, or for a weapon ability a basic attack's cost scaled by AP (2 AP → 3, 3 AP → 5),
    /// or the flat cost of a movement ability. Spells and everything else are free.
    /// </summary>
    public static int Cost(AbilityDefinition ability, StaminaRules rules) =>
        ability.Stamina?.Cost
        ?? (IsWeaponAbility(ability) ? (rules.AttackCost * ability.ApCost + 1) / 2
            : ability.Move is not null ? rules.MoveAbilityCost
            : 0);

    /// <summary>Stamina a queued action costs when its tick is reached. A prepared reaction pays when it fires, so it's 0 here.</summary>
    public static int Cost(PlannedAction action, CombatProfile profile, StaminaRules rules) => action.Type switch
    {
        ActionType.MeleeAttack or ActionType.RangedAttack => rules.AttackCost,
        ActionType.Ability when profile.FindAbility(action.AbilityId) is { IsPrepared: false } ability => Cost(ability, rules),
        _ => 0,
    };

    /// <summary>Stamina an attack knocks out before poise: none for a spell.</summary>
    public static int Impact(CombatProfile attacker, AbilityDefinition? ability, StaminaRules rules) =>
        IsSpell(ability) ? 0 : ability?.Stamina?.Impact ?? attacker.Stamina?.Impact ?? rules.DefaultImpact;
}
