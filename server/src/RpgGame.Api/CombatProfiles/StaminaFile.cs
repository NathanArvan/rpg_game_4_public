using RpgGame.Domain.Entities;
using RpgGame.Rules;

namespace RpgGame.Api.CombatProfiles;

/// <summary>A <c>"stamina"</c> block in <c>profiles.json</c> or <c>classes.json</c> (SPRINT_STAMINA_PROTOTYPE T2, P2).</summary>
internal sealed class StaminaFile
{
    public int? Max { get; set; }
    public int? Defence { get; set; }
    public string? Kind { get; set; }
    public int? DodgeCost { get; set; }
    public int? BlockValue { get; set; }
    public bool? BlocksRanged { get; set; }
    public int? Poise { get; set; }
    public int? Armour { get; set; }
    public int? Impact { get; set; }

    /// <summary>Checks the block; <paramref name="fail"/> throws, naming whose it is.</summary>
    public StaminaValues ToValues(Func<string, string> fail)
    {
        if (Max is not >= 1) fail("'stamina.max' must be at least 1");
        if (Defence is null) fail("'stamina.defence' is required");
        var kind = Kind?.Trim().ToLowerInvariant();
        if (kind is not ("dodge" or "block")) fail("'stamina.kind' must be \"dodge\" or \"block\"");
        if (kind == "dodge" && (BlockValue is not null || BlocksRanged is not null))
            fail("'stamina.blockValue' and 'stamina.blocksRanged' need 'kind': \"block\"");
        if (kind == "block" && DodgeCost is not null) fail("'stamina.dodgeCost' needs 'kind': \"dodge\"");
        foreach (var (name, value) in new[]
                 { ("dodgeCost", DodgeCost), ("blockValue", BlockValue), ("poise", Poise), ("armour", Armour), ("impact", Impact) })
            if (value < 0) fail($"'stamina.{name}' can't be negative");
        return new StaminaValues
        {
            Max = Max!.Value, Defence = Defence!.Value, Kind = kind!, DodgeCost = DodgeCost ?? 2, BlockValue = BlockValue ?? 0,
            BlocksRanged = BlocksRanged ?? false, Poise = Poise ?? 0, Armour = Armour ?? 0, Impact = Impact ?? 2,
        };
    }

    public static StaminaProfile ToRules(StaminaValues v) => new(
        v.Max, v.Defence, v.Kind == "block" ? DefenceKind.Block : DefenceKind.Dodge,
        v.DodgeCost, v.BlockValue, v.BlocksRanged, v.Poise, v.Armour, v.Impact);
}
