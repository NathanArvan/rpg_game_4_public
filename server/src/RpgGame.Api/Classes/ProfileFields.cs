using RpgGame.Domain.Entities;
using RpgGame.Rules;

namespace RpgGame.Api.Classes;

/// <summary>
/// The numeric combat profile fields, by their <c>profiles.json</c> names (H2.1, SPRINT_H2_1 K1): what a class's
/// <c>base</c>, <c>perLevel</c> and level <c>gain</c>s and a trait's <c>profile</c> / <c>profilePerLevel</c> may add to.
/// The damage die is the one non-numeric field (a class's <c>base</c> only).
/// </summary>
internal static class ProfileFields
{
    public const string Hp = "hp", Move = "move", Speed = "speed", MeleeAccuracy = "meleeAccuracy",
        RangedAccuracy = "rangedAccuracy", Dodge = "dodge", Ap = "ap", VisionRange = "visionRange",
        Perception = "perception", ConditionResist = "conditionResist", Damage = "damage";

    /// <summary>Every numeric field, in the order class files list them.</summary>
    public static readonly IReadOnlyList<string> Numeric =
        [Hp, Move, Speed, MeleeAccuracy, RangedAccuracy, Dodge, Ap, VisionRange, Perception, ConditionResist];

    private static readonly HashSet<string> NumericSet = new(Numeric, StringComparer.Ordinal);

    public static bool IsNumeric(string field) => NumericSet.Contains(field);

    /// <summary>Adds <paramref name="amount"/> to one numeric field of <paramref name="v"/>.</summary>
    public static void Add(CombatProfileValues v, string field, int amount)
    {
        switch (field)
        {
            case Hp: v.MaxHp += amount; break;
            case Move: v.MovementRange += amount; break;
            case Speed: v.Speed += amount; break;
            case MeleeAccuracy: v.MeleeAccuracy += amount; break;
            case RangedAccuracy: v.RangedAccuracy += amount; break;
            case Dodge:
                v.Dodge += amount;
                if (v.Stamina is not null) v.Stamina.Defence += amount; // SPRINT_STAMINA_PROTOTYPE P2
                break;
            case Ap: v.MaxAp = (v.MaxAp ?? CombatProfile.DefaultMaxAp) + amount; break;
            case VisionRange: v.VisionRange = (v.VisionRange ?? RulesConfig.DefaultVisionRange) + amount; break;
            case Perception: v.Perception = (v.Perception ?? 0) + amount; break;
            case ConditionResist: v.ConditionResist = (v.ConditionResist ?? 0) + amount; break;
            default: throw new ArgumentException($"Unknown profile field '{field}'.", nameof(field));
        }
    }
}
