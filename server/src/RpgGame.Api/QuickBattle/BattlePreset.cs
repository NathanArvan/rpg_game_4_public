using RpgGame.Domain.Entities;

namespace RpgGame.Api.QuickBattle;

/// <summary>A ready-made battle loaded from <c>QuickBattle/Presets/*.json</c>.</summary>
/// <param name="MapId">The map file it's fought on (3M.2), or null for a blank map of <see cref="GridWidth"/>×<see cref="GridHeight"/>.</param>
/// <param name="MapName">The map's name, or null for a blank map.</param>
/// <param name="Terrain">The map's terrain rows (blank: all floor).</param>
public sealed record BattlePreset(
    string Id,
    string Name,
    string Description,
    int Order,
    int GridWidth,
    int GridHeight,
    IReadOnlyList<PresetCombatant> Combatants,
    string? MapId = null,
    string? MapName = null,
    IReadOnlyList<string>? Terrain = null)
{
    /// <summary>The map's ley points as authored (3M.5); empty for none.</summary>
    public IReadOnlyList<RpgGame.Rules.LeyPointSpec> LeyPoints { get; init; } = [];

    /// <summary>The map's height rows (3M.4); null for a flat map.</summary>
    public IReadOnlyList<string>? Heights { get; init; }

    /// <summary>Fog of war (Phase 3C, SPRINT_3C V5): each viewer is sent only what their characters see. Default off.</summary>
    public bool FogOfWar { get; init; }

    /// <summary>How allies share sight (3C.2, SPRINT_3C S1): "shared" or "callout". Quick Battle's one user sees all their
    /// characters, so "callout" only matters for a preset played in a session (S8).</summary>
    public string IntelSharing { get; init; } = RpgGame.Domain.Entities.IntelSharingModes.Shared;
}

/// <param name="Side">"party" (controlled by the player) or "enemy".</param>
/// <param name="Profile">The combatant's combat profile with the preset's overrides applied.</param>
/// <param name="IsAiControlled">Enemies default to AI-controlled.</param>
/// <param name="StartHp">HP at the start of the battle; null = max HP (3B.3).</param>
public sealed record PresetCombatant(
    string Name,
    string Side,
    CombatProfileValues Profile,
    int X,
    int Y,
    bool IsAiControlled,
    int? StartHp = null)
{
    /// <summary>Starts the battle Hidden from its enemies (3C.3, SPRINT_3C H2): the preset's <c>"hidden": true</c>.</summary>
    public bool Hidden { get; init; }

    /// <summary>
    /// Its class's escape (SPRINT_STAMINA_PROTOTYPE E1, E2), added to the loadout only when the battle uses the stamina rules;
    /// null for one built from a profile.
    /// </summary>
    public AbilityValues? Escape { get; init; }

    /// <summary>A fresh copy of the profile for one battle: stamina values and the escape only with the stamina rules.</summary>
    public CombatProfileValues ProfileFor(bool staminaRules)
    {
        if (!staminaRules) return Profile.WithoutStamina();
        var profile = Profile.Copy();
        if (Escape is not null && profile.Abilities?.Any(a => a.Id == Escape.Id) != true)
            profile.Abilities = [.. profile.Abilities ?? [], Escape.Copy()];
        return profile;
    }
}
