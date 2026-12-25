namespace RpgGame.Api.Contracts.Hub;

/// <summary>One ability of a combatant's loadout, as the client needs it to plan (3B.3).</summary>
/// <param name="ApCost">AP the ability costs when queued.</param>
/// <param name="Cooldown">Rounds it can't be planned after the round it was used.</param>
/// <param name="Move">How the ability moves its caster (Dash, Charge), or null if it doesn't.</param>
/// <param name="AppliesConditions">The conditions it applies (3B.4).</param>
/// <param name="Activation">"active" (resolves at its queue position) or "prepared" (watches for its trigger, 3B.6 PR 2).</param>
/// <param name="Trigger">What sets off a prepared ability (3B.6 PR 2); null for an active one.</param>
/// <param name="Channeled">Effects it gains while its user Channels strong enough ley energy (3M.5); null for none.</param>
/// <param name="RequiresChanneling">It only does anything while its user stands on a ley point (3M.5).</param>
/// <param name="Stamina">Only with the stamina rules.</param>
public record AbilityDto(
    string Id,
    string Name,
    string Description,
    int ApCost,
    int Cooldown,
    IReadOnlyList<string> Tags,
    AbilityTargetingDto Targeting,
    AbilityMoveDto? Move = null,
    IReadOnlyList<AbilityConditionDto>? AppliesConditions = null,
    string Activation = "active",
    AbilityTriggerDto? Trigger = null,
    AbilityChanneledDto? Channeled = null,
    bool RequiresChanneling = false,
    AbilityStaminaDto? Stamina = null);

/// <summary>An ability with the stamina rules (SPRINT_STAMINA_PROTOTYPE T3).</summary>
/// <param name="Cost">Stamina it costs; a prepared reaction pays only if it fires.</param>
/// <param name="IsAttack">A weapon attack: a Winded combatant can't use it.</param>
/// <param name="IsEffort">Attacking or moving: the AP it costs brings no stamina back.</param>
/// <param name="Restores">Stamina it gives its user at the start of its tick (Hold Fast); 0 for most.</param>
public record AbilityStaminaDto(int Cost, bool IsAttack, bool IsEffort, int Restores = 0);

/// <summary>An ability's channeled effects (3M.5, SPRINT_3M M18).</summary>
/// <param name="MinPower">The power for the ability its user must be Channeling (an aspect it's tagged with counts one higher).</param>
/// <param name="Aspect">An aspect the cell must carry, or null for any ley energy.</param>
/// <param name="Description">What they do, in words ("On flame ley energy of power 3+: Burning for 2 more rounds").</param>
/// <param name="AppliesConditions">The conditions they apply.</param>
public record AbilityChanneledDto(
    int MinPower,
    string? Aspect,
    string Description,
    IReadOnlyList<AbilityConditionDto> AppliesConditions);

/// <summary>
/// A ley affinity (3M.5, SPRINT_3M M17): what Channeling does for the combatant, per point of power. Public for every
/// combatant until 3C (LEY_LINES.md L17).
/// </summary>
/// <param name="PerPower">Condition modifiers per power.</param>
/// <param name="CooldownReduction">Rounds off an ability's cooldown per power (total max 2, never below 1).</param>
/// <param name="HealingDone">Healing added to each heal effect per power.</param>
public record LeyAffinityDto(
    string Id,
    string Name,
    string Description,
    ConditionModifiersDto PerPower,
    int CooldownReduction,
    int HealingDone);

/// <summary>
/// A class trait on a combatant (H2.1, SPRINT_H2_1 T4), for the tracker's and the token's tooltips. Profile-modifier traits are
/// already in the combatant's numbers; always-on ones change rolls and are named in the feed.
/// </summary>
/// <param name="Description">What it does, in words.</param>
public record TraitDto(
    string Id,
    string Name,
    string Description);

/// <summary>What sets off a prepared ability (3B.6 PR 2).</summary>
/// <param name="Kind">"enemy_enters_reach", "enemy_moves_within", "attacked" or "ally_attacked".</param>
/// <param name="Range">Cells, for "enemy_moves_within" and "ally_attacked".</param>
/// <param name="AttackKind">For "attacked": "melee", "ranged" or null (any).</param>
/// <param name="Description">The trigger in words, for tooltips ("Reacts when an enemy steps into reach").</param>
public record AbilityTriggerDto(
    string Kind,
    int? Range,
    string? AttackKind,
    string Description);

/// <summary>An ability's move effect (3B.3).</summary>
/// <param name="To">"cell" (planned with a target cell) or "target" (to the free cell next to the ability's target closest to the caster).</param>
/// <param name="MaxCells">Most cells it covers.</param>
/// <param name="UsesMovementBudget">The cells come out of the round's movement range; false = on top of it (Dash).</param>
public record AbilityMoveDto(
    string To,
    int MaxCells,
    bool UsesMovementBudget);

/// <param name="Kind">"self" (the caster only), "combatant" (one chosen target), "combatants" (up to <paramref name="Count"/> chosen) or "auto" (found when it resolves).</param>
/// <param name="Filter">"enemy", "ally", "any" or "downed_ally".</param>
/// <param name="Range">Chebyshev cells from the caster when it resolves (for an ability that moves: when the move starts). 0 for "self".</param>
/// <param name="Count">"combatants": max chosen targets. "auto": max hit (null = all).</param>
/// <param name="IncludeSelf">Ally abilities: the caster can target itself.</param>
public record AbilityTargetingDto(
    string Kind,
    string Filter,
    int Range,
    int? Count,
    bool IncludeSelf);

/// <summary>
/// One ability activation in a tick (3B.3). Its attacks are in the tick's attack list with the same
/// <see cref="AbilityId"/>, its heals in the tick's heal list. <see cref="WastedReason"/> is set
/// only when the activation itself failed: refused ("on_cooldown", "not_in_loadout"), or an "auto"
/// ability that found nobody ("no_targets", which still starts the cooldown). For an "auto"
/// ability, <see cref="TargetIds"/> are the targets it found.
/// </summary>
/// <param name="StaminaRestored">Stamina it gave its user back at the start of the tick (Hold Fast); null for an ability that gives none.</param>
public record AbilityUseResult(
    string CombatantId,
    string CombatantName,
    string AbilityId,
    string AbilityName,
    IReadOnlyList<string> TargetIds,
    string? WastedReason,
    string FeedText,
    int? StaminaRestored = null);
