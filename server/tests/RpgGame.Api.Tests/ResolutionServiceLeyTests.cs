using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Models;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

// Ley points (3M.5, SPRINT_3M M16–M18) through ResolutionService: the Channeling share in the payload and feed (only when
// non-zero, so older lines read exactly as before), the not_channeling line, and the map keeping its ley points.
public partial class ResolutionServiceTests
{
    private static readonly LeyPointEntry Heart = new("heart", "point", 3, null, new Position(5, 5), null, null);

    [Fact]
    public async Task Ley_RavagerOnTheHeart_FeedShowsTheChannelingShare()
    {
        await using var s = new Scene { LeyPoints = [Heart] };
        var bruiser = s.Player("Bruiser", (5, 5), TestProfiles.Catalog.Find("bruiser")!.Snapshot());
        var goblin = s.Monster("Goblin", (6, 5));
        s.Melee(bruiser, goblin);

        // Bruiser: melee +2, d8 5, + 3 channeling (Ravager × power 3).
        var result = await s.Run(new ScriptedDice(10, 5));

        var attack = Assert.Single(Assert.Single(result.Ticks).Attacks);
        Assert.Equal("Bruiser strikes Goblin for 8 damage (+3 channeling) (HP: 20 → 12)", attack.FeedText);
        Assert.Equal((8, 3, 0), (attack.Damage, attack.ChannelingDamage, attack.ConditionDamage));
        Assert.Equal(["heart"], Assert.Single(s.MapWrites).LeyPoints!.Select(l => l.Id)); // the map keeps its ley points
    }

    [Fact]
    public async Task Ley_MarksmanAndWarden_RollShowsTheChannelingShares()
    {
        await using var s = new Scene { LeyPoints = [Heart with { At = new Position(0, 0) }, Heart with { Id = "stone", At = new Position(8, 0), Power = 2 }] };
        var scout = s.Player("Scout", (0, 0), TestProfiles.Catalog.Find("scout")!.Snapshot());
        var warden = TestProfiles.Values();
        warden.LeyAffinities = [TestProfiles.Catalog.Affinities.Find("warden")!.Copy()];
        var knight = s.Monster("Knight", (8, 0), profile: warden);
        s.Ranged(scout, knight);

        var result = await s.Run(new ScriptedDice(10, 3));

        var roll = Assert.Single(Assert.Single(result.Ticks).Attacks).Roll!;
        Assert.Equal((2 + 3, 3, 0), (roll.Accuracy, roll.ChannelingAccuracy, roll.ConditionAccuracy));
        Assert.Equal((10 + 2, 2, 0), (roll.TargetDodge, roll.ChannelingDodge, roll.ConditionDodge));
    }

    [Fact]
    public async Task Ley_NoAffinity_OnTheHeart_LineIsUnchanged()
    {
        await using var s = new Scene { LeyPoints = [Heart] };
        var a = s.Monster("Goblin A", (5, 5));
        var b = s.Monster("Goblin B", (6, 5));
        s.Melee(a, b);

        var attack = Assert.Single(Assert.Single((await s.Run(new ScriptedDice(10, 5))).Ticks).Attacks);
        Assert.Equal("Goblin A strikes Goblin B for 5 damage (HP: 20 → 15)", attack.FeedText);
        Assert.Equal(0, attack.ChannelingDamage);
    }

    [Fact]
    public async Task Ley_MenderHeal_FeedShowsTheChannelingShare()
    {
        await using var s = new Scene { LeyPoints = [Heart with { Power = 2 }] };
        var mira = s.Player("Mira", (5, 5), TestProfiles.Catalog.Find("skirmisher")!.Snapshot());
        var hero = s.Player("Hero", (6, 5), hp: 5);
        s.Queue(mira, Ability("mend", hero));

        var result = await s.Run(new ScriptedDice(3)); // d6 3 + 2 + 2 channeling (Mender × power 2)

        var heal = Assert.Single(Assert.Single(result.Ticks).Heals!);
        Assert.Equal("Mira's Mend heals Hero for 7 (+2 channeling) (HP: 5 → 12)", heal.FeedText);
        Assert.Equal((7, 2), (heal.Amount, heal.ChannelingHealing));
    }

    [Fact]
    public async Task Ley_LeyBurstOffALeyPoint_IsWasted_NotChanneling()
    {
        await using var s = new Scene { LeyPoints = [Heart] };
        var profile = TestProfiles.Catalog.Find("skirmisher")!.Snapshot();
        profile.Abilities = [TestProfiles.Catalog.Abilities.Find("ley_burst")!.Copy()];
        var mira = s.Player("Mira", (0, 0), profile);
        s.Monster("Goblin", (1, 0));
        s.Queue(mira, Ability("ley_burst", null));

        var result = await s.Run(new ScriptedDice());

        var use = Assert.Single(Assert.Single(result.Ticks).AbilityUses!);
        Assert.Equal(("not_channeling", "Mira uses Ley Burst, but isn't on a ley point"), (use.WastedReason, use.FeedText));
        Assert.Empty(result.Ticks[0].Attacks);
        Assert.Contains(s.CooldownWrites, w => w.Id == mira && w.Cooldowns.GetValueOrDefault("ley_burst") == 3); // still starts
    }
}
