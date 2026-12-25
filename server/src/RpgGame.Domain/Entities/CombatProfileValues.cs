namespace RpgGame.Domain.Entities;

/// <summary>
/// A combatant's resolved combat profile (roadmap 3B.1), copied from a preset when the combatant
/// joins an encounter, with any battle-preset overrides already applied. Stored as JSON on
/// <see cref="EncounterCombatant"/> so a running encounter never depends on the preset catalog.
/// </summary>
public class CombatProfileValues
{
    /// <summary>Preset key, e.g. "bruiser".</summary>
    public string ProfileId { get; set; } = "";
    /// <summary>Preset display name, e.g. "Bruiser".</summary>
    public string ProfileName { get; set; } = "";
    public int MaxHp { get; set; }
    public int MovementRange { get; set; }
    public int Speed { get; set; }
    public int MeleeAccuracy { get; set; }
    public int RangedAccuracy { get; set; }
    public int Dodge { get; set; }
    /// <summary>Damage die, e.g. "d8".</summary>
    public string BaseDamage { get; set; } = "";
    /// <summary>Action points per round (3B.2). Null on rows stored before 3B.2: read as the default.</summary>
    public int? MaxAp { get; set; }
    /// <summary>
    /// Goes Downed at 0 HP instead of dying (3B.5). Null (the usual case, and rows stored before
    /// 3B.5) means by side: party combatants go down, monsters die.
    /// </summary>
    public bool? CanBeDowned { get; set; }
    /// <summary>
    /// The combatant's ability loadout (3B.3): full copies of the definitions. Null on rows stored
    /// before 3B.3: no abilities.
    /// </summary>
    public List<AbilityValues>? Abilities { get; set; }
    /// <summary>
    /// Percent chance (0–100) to resist a harmful condition from an enemy (3B.4 PR 2). Null on rows stored
    /// before it existed: 0.
    /// </summary>
    public int? ConditionResist { get; set; }
    /// <summary>
    /// Makes passive opportunity attacks on enemies stepping out of its reach (3B.6). Null (the usual case, and
    /// rows stored before 3B.6) means yes.
    /// </summary>
    public bool? OpportunityAttacks { get; set; }
    /// <summary>
    /// Ley affinities (3M.5, SPRINT_3M M17): full copies of the definitions, what Channeling a ley cell does for it. Null
    /// (and rows stored before 3M.5) means none.
    /// </summary>
    public List<AffinityValues>? LeyAffinities { get; set; }
    /// <summary>
    /// How far the combatant sees, in cells (Phase 3C, SPRINT_3C V3). Null on rows stored before 3C: the default 8.
    /// </summary>
    public int? VisionRange { get; set; }

    /// <summary>
    /// Bonus to spotting Hidden enemies (3C.3, SPRINT_3C H7). Null on rows stored before 3C.3, and whenever it's 0.
    /// </summary>
    public int? Perception { get; set; }

    /// <summary>
    /// Class traits (H2.1, SPRINT_H2_1 T4): full copies, always-on ones with their modifiers. Null (the usual case for monsters,
    /// and rows stored before H2.1) means none.
    /// </summary>
    public List<TraitValues>? Traits { get; set; }

    // Trait hooks (H2.1, SPRINT_H2_1 T5): set by class traits (Field Medic, Ley-Touched, Ambusher), null when unused, like
    // OpportunityAttacks. A monster profile or an item could set them too.

    /// <summary>Basic actions that cost this combatant a different AP (T6: Field Medic's Stabilize, Relentless' Disengage). Null = none.</summary>
    public List<ApCostValues>? ApCosts { get; set; }

    /// <summary>Added to the power of a ley cell it Channels, at most 4 (T7: Ley-Touched). Null = 0.</summary>
    public int? ChannelingPowerBonus { get; set; }

    /// <summary>Extra accuracy attacking from hiding, on top of the ambush's own +2 (T8: Ambusher). Null = 0.</summary>
    public int? AmbushAccuracyBonus { get; set; }

    /// <summary>Extra damage attacking from hiding (T8: Ambusher). Null = 0.</summary>
    public int? AmbushDamageBonus { get; set; }

    /// <summary>
    /// Stamina values, for a battle with the stamina rules (SPRINT_STAMINA_PROTOTYPE P2). Null on older rows. Left out of
    /// JSON when null, so battles without those rules keep their setup hash.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StaminaValues? Stamina { get; set; }

    /// <summary>These values without anything only the stamina rules read.</summary>
    public CombatProfileValues WithoutStamina()
    {
        var copy = Copy();
        copy.Stamina = null;
        foreach (var a in copy.Abilities ?? []) a.Stamina = null;
        return copy;
    }

    /// <summary>A deep copy (each combatant row needs its own instance). Copies every field, so keep it in step with them.</summary>
    public CombatProfileValues Copy() => new()
    {
        ProfileId = ProfileId,
        ProfileName = ProfileName,
        MaxHp = MaxHp,
        MovementRange = MovementRange,
        Speed = Speed,
        MeleeAccuracy = MeleeAccuracy,
        RangedAccuracy = RangedAccuracy,
        Dodge = Dodge,
        BaseDamage = BaseDamage,
        MaxAp = MaxAp,
        CanBeDowned = CanBeDowned,
        Abilities = Abilities?.Select(a => a.Copy()).ToList(),
        ConditionResist = ConditionResist,
        OpportunityAttacks = OpportunityAttacks,
        LeyAffinities = LeyAffinities?.Select(a => a.Copy()).ToList(),
        VisionRange = VisionRange,
        Perception = Perception,
        Traits = Traits?.Select(t => t.Copy()).ToList(),
        ApCosts = ApCosts?.Select(c => c.Copy()).ToList(),
        ChannelingPowerBonus = ChannelingPowerBonus,
        AmbushAccuracyBonus = AmbushAccuracyBonus,
        AmbushDamageBonus = AmbushDamageBonus,
        Stamina = Stamina?.Copy(),
    };
}
