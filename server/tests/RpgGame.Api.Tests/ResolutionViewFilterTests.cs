using System.Text.Json;
using RpgGame.Api.Abilities;
using RpgGame.Api.Conditions;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Services;
using RpgGame.Domain.Entities;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

/// <summary>
/// A player's copy of a fogged round (3C PR 2, SPRINT_3C V7): one test per row of V7's table, through the same
/// <see cref="ResolutionPayloadBuilder"/> that maps the GM's full round.
/// </summary>
public class ResolutionViewFilterTests
{
    private static readonly string Hero = Guid.NewGuid().ToString();
    private static readonly string Ally = Guid.NewGuid().ToString();
    private static readonly string Gob = Guid.NewGuid().ToString();
    private static readonly string Archer = Guid.NewGuid().ToString();

    private static CombatantState Party(string id, string name, int x, int y, int vision = 4, int hp = 20, int ranged = 0,
        IReadOnlyList<AbilityDefinition>? abilities = null) =>
        new(id, name, hp, CombatProfile.Default with { VisionRange = vision, RangedAccuracy = ranged, CanBeDowned = true, Abilities = abilities ?? [] },
            new GridPosition(x, y)) { Team = "party" };

    private static CombatantState Enemy(string id, string name, int x, int y, int ranged = 0, int hp = 10,
        IReadOnlyList<AbilityDefinition>? abilities = null) =>
        new(id, name, hp, CombatProfile.Default with { RangedAccuracy = ranged, Abilities = abilities ?? [] }, new GridPosition(x, y))
        { Team = "enemy" };

    private static AbilityDefinition Ability(string id) => AbilityMapping.ToRules(TestProfiles.Catalog.Abilities.Find(id)!);

    /// <summary>A resolved round: the GM's payload and the hero's user's (seeing through <see cref="Hero"/> only).</summary>
    private sealed record Round(ResolutionPayload Gm, ResolutionPayload Player, ResolvedRound Resolved);

    private static Round Play(
        EncounterState start, Dictionary<string, IReadOnlyList<PlannedAction>> plans, params int[] dice)
    {
        var scripted = new ScriptedDice(dice);
        var outcome = RoundResolver.Resolve(start, plans, scripted);
        Assert.Equal(0, scripted.Remaining);

        var records = new Dictionary<string, CombatantRecord>();
        var entities = new List<EncounterCombatant>();
        foreach (var (c, i) in start.Combatants.Select((c, i) => (c, i)))
        {
            var entity = new EncounterCombatant
            {
                Id = Guid.Parse(c.Id), SortOrder = i, UserId = c.Team == "party" ? "u1" : "gm", CharacterName = c.Name,
                CombatantType = c.Team == "party" ? "player" : "monster", Profile = TestProfiles.Values(),
            };
            entities.Add(entity);
            records[c.Id] = new CombatantRecord(c.Id, c.Hp, entity, c, []);
        }
        var lookup = new Dictionary<string, ConditionValues> { [RulesConfig.GuardedId] = ConditionCatalog.Guarded };
        var finalConditions = start.Combatants.ToDictionary(c => c.Id, _ => new List<ActiveConditionValues>());
        var builder = new ResolutionPayloadBuilder(records, lookup, start, outcome, entities, finalConditions, 2);
        var full = builder.Build();
        var resolved = new ResolvedRound(full, new ResolutionViews(full, builder, start, outcome));
        return new Round(full, resolved.For(new Viewer("u1", IsGm: false, [Hero])), resolved);
    }

    private static string Json(object payload) => JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact]
    public void TheGm_GetsTheFullRound_AndPlayersAFoggedCopy()
    {
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Gob, "Goblin", 15, 1)]);
        var round = Play(start, new() { [Gob] = [PlannedAction.Move(12, 1)] });

        Assert.Same(round.Gm, round.Resolved.For(new Viewer("gm", IsGm: true, [])));
        Assert.False(round.Gm.Fogged);
        Assert.True(round.Player.Fogged);
        Assert.Null(round.Gm.Ticks[0].Sightings);
        Assert.Null(round.Gm.Ticks[0].Movements.Single().PathSteps);
    }

    [Fact]
    public void AnEnemyNeverSeen_IsLeftOutOfEverything()
    {
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Gob, "Goblin", 15, 1)]);
        var round = Play(start, new() { [Gob] = [PlannedAction.Move(12, 1)], [Hero] = [PlannedAction.Defend()] });

        Assert.Single(round.Gm.Ticks[0].Movements);
        Assert.Empty(round.Player.Ticks[0].Movements);
        Assert.DoesNotContain(round.Player.Queues, q => q.CombatantId == Gob);
        Assert.DoesNotContain(round.Player.UpdatedCombatants, c => c.Id == Gob);
        Assert.Contains(round.Player.UpdatedCombatants, c => c.Id == Hero);
        Assert.Empty(round.Player.Ticks[0].Sightings!);
        Assert.DoesNotContain(Gob, Json(round.Player));
        Assert.DoesNotContain("Goblin", Json(round.Player));
    }

    [Fact]
    public void AnEnemyWalkingIntoView_KeepsTheStepsItWasSeenAt()
    {
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Gob, "Goblin", 9, 1)]);
        var round = Play(start, new() { [Gob] = [PlannedAction.Move(3, 1)] });

        var move = round.Player.Ticks[0].Movements.Single();
        Assert.Equal([5, 6], move.PathSteps);
        Assert.Equal([new PositionDto(4, 1), new PositionDto(3, 1)], move.Path);
        Assert.Equal(new PositionDto(3, 1), move.FinalPosition);
        Assert.Equal(7, round.Gm.Ticks[0].Movements.Single().Path.Count);
        Assert.Contains(round.Player.UpdatedCombatants, c => c.Id == Gob);
        Assert.Equal(new PositionDto(3, 1), round.Player.UpdatedCombatants.Single(c => c.Id == Gob).Position);
    }

    [Fact]
    public void AnEnemyWalkingOutOfView_HasNoFinalPosition()
    {
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Gob, "Goblin", 3, 1)]);
        var round = Play(start, new() { [Gob] = [PlannedAction.Move(9, 1)] });

        var move = round.Player.Ticks[0].Movements.Single();
        Assert.Equal([0, 1], move.PathSteps);
        Assert.Equal([new PositionDto(3, 1), new PositionDto(4, 1)], move.Path);
        Assert.Null(move.FinalPosition);
        Assert.DoesNotContain(round.Player.UpdatedCombatants, c => c.Id == Gob);
        // Its queue keeps the tick it was seen in, without the cell it was heading for.
        var queued = round.Player.Queues.Single(q => q.CombatantId == Gob).Actions.Single();
        Assert.Equal(0, queued.Tick);
        Assert.Null(queued.TargetCell);
        Assert.Null(round.Player.Queues.Single(q => q.CombatantId == Gob).Actions.Single().TargetCombatantId);
    }

    [Fact]
    public void AStillEnemy_TheViewerWalksIntoViewOf_IsASighting()
    {
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1, vision: 3), Enemy(Gob, "Goblin", 9, 1)]);
        var round = Play(start, new() { [Hero] = [PlannedAction.Move(6, 1)] });

        var sighting = round.Player.Ticks[0].Sightings!.Single();
        Assert.Equal(Gob, sighting.CombatantId);
        Assert.Equal("Goblin", sighting.CombatantName);
        Assert.Equal(new PositionDto(9, 1), sighting.Position);
        Assert.Equal([6], sighting.Steps);
        Assert.True(sighting.SeenAfterMovement);
    }

    [Fact]
    public void AnAttackFromTheFog_IsAnonymous()
    {
        // The archer (7 away) shoots the hero, who sees 4: d20 15 + 2 ≥ 10, 3 damage.
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Archer, "Goblin Archer", 7, 1, ranged: 2)]);
        var round = Play(start, new() { [Archer] = [PlannedAction.Ranged(Hero)] }, 15, 3);

        var gm = round.Gm.Ticks[0].Attacks.Single();
        Assert.Equal("Goblin Archer shoots at Hero for 3 damage (HP: 20 → 17)", gm.FeedText);

        var attack = round.Player.Ticks[0].Attacks.Single();
        Assert.Null(attack.AttackerId);
        Assert.Null(attack.AttackerName);
        Assert.Equal(Hero, attack.TargetId);
        Assert.Equal(3, attack.Damage);
        Assert.Equal(17, attack.TargetNewHp);
        Assert.Equal("An unseen enemy hits Hero for 3 damage (HP: 20 → 17)", attack.FeedText);
        Assert.Equal(15, attack.Roll!.D20);
        Assert.Equal(2, attack.Roll.Accuracy);
        Assert.DoesNotContain(Archer, Json(round.Player));
        Assert.DoesNotContain("Archer", Json(round.Player));
    }

    [Fact]
    public void AnUnseenAttackersMiss_ReadsAsAMiss_AndAWastedOneIsDropped()
    {
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Archer, "Goblin Archer", 7, 1)]);
        var miss = Play(start, new() { [Archer] = [PlannedAction.Ranged(Hero)] }, 2);
        Assert.Equal("An unseen enemy misses Hero", miss.Player.Ticks[0].Attacks.Single().FeedText);

        // A melee attack from 7 away is wasted: nothing reached the hero, so nothing to tell.
        var wasted = Play(start, new() { [Archer] = [PlannedAction.Melee(Hero)] });
        Assert.Single(wasted.Gm.Ticks[0].Attacks);
        Assert.Empty(wasted.Player.Ticks[0].Attacks);
    }

    [Fact]
    public void AShotIntoTheFog_IsHitOrMissOnly()
    {
        // The hero sees 4 and shoots the goblin 7 away: d20 15 ≥ 10, 6 damage the hero isn't told about.
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Gob, "Goblin", 7, 1)]);
        var round = Play(start, new() { [Hero] = [PlannedAction.Ranged(Gob)] }, 15, 6);

        var attack = round.Player.Ticks[0].Attacks.Single();
        Assert.Equal(Hero, attack.AttackerId);
        Assert.Null(attack.TargetId);
        Assert.Null(attack.TargetName);
        Assert.True(attack.Hit);
        Assert.Equal(0, attack.Damage);
        Assert.Equal(0, attack.TargetNewHp);
        Assert.Equal(0, attack.Roll!.TargetDodge);
        Assert.Equal("Hero's shot at an unseen enemy hits", attack.FeedText);
        Assert.Equal("Hero shoots at Goblin for 6 damage (HP: 10 → 4)", round.Gm.Ticks[0].Attacks.Single().FeedText);
        // The hero's own queue is whole, but the target it never saw is left out.
        Assert.Null(round.Player.Queues.Single(q => q.CombatantId == Hero).Actions.Single().TargetCombatantId);
        Assert.DoesNotContain(Gob, Json(round.Player));
    }

    [Fact]
    public void AnEnemyDroppedInTheFog_IsNotReportedDefeated()
    {
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Gob, "Goblin", 7, 1, hp: 3)]);
        var round = Play(start, new() { [Hero] = [PlannedAction.Ranged(Gob)] }, 15, 6);

        Assert.Equal([Gob], round.Gm.DefeatedCombatantIds);
        Assert.Empty(round.Player.DefeatedCombatantIds);
        Assert.False(round.Player.Ticks[0].Attacks.Single().TargetDefeated);
    }

    [Fact]
    public void AnEnemyDroppedInView_IsReportedDefeated()
    {
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Gob, "Goblin", 3, 1, hp: 3)]);
        var round = Play(start, new() { [Hero] = [PlannedAction.Ranged(Gob)] }, 15, 6);

        Assert.Equal([Gob], round.Player.DefeatedCombatantIds);
        Assert.Equal("Hero shoots at Goblin for 6 damage — defeated!", round.Player.Ticks[0].Attacks.Single().FeedText);
    }

    [Fact]
    public void AlliesAreAlwaysVisible_EvenOutOfTheViewersSight()
    {
        // The ally is 15 cells away, out of the hero's sight: its move and queue still arrive whole.
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Party(Ally, "Ally", 15, 1), Enemy(Gob, "Goblin", 19, 1)]);
        var round = Play(start, new() { [Ally] = [PlannedAction.Move(12, 1)] });

        var move = round.Player.Ticks[0].Movements.Single();
        Assert.Equal(Ally, move.CombatantId);
        Assert.Null(move.PathSteps);
        Assert.Equal(4, move.Path.Count);
        Assert.Equal(new PositionDto(12, 1), round.Player.Queues.Single(q => q.CombatantId == Ally).Actions.Single().TargetCell);
    }

    [Fact]
    public void AnEnemysPreparedReaction_StaysPrivate_UntilItFires()
    {
        var brace = Ability("brace");
        var start = new EncounterState(20, 3, [
            Party(Hero, "Hero", 0, 1, abilities: [brace]),
            Enemy(Gob, "Goblin", 3, 1, abilities: [brace]),
        ]);
        var round = Play(start, new()
        {
            [Hero] = [PlannedAction.Ability("brace")],
            [Gob] = [PlannedAction.Ability("brace")],
        });

        Assert.Equal(2, round.Gm.Ticks[0].Watching!.Count);
        Assert.Equal([Hero], round.Player.Ticks[0].Watching!.Select(w => w.CombatantId));
        Assert.Equal(2, round.Gm.UnusedReactions!.Count);
        Assert.Equal([Hero], round.Player.UnusedReactions!.Select(u => u.CombatantId));
    }

    [Fact]
    public void AnOpportunityAttackFromTheFog_HidesTheReactor()
    {
        // A Downed-adjacent case is rare; here the viewer sees nothing past 0: the hero (vision 0) walks away from the
        // goblin, which strikes as it leaves (d20 18, damage 4).
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 5, 1, vision: 0), Enemy(Gob, "Goblin", 6, 1)]);
        var round = Play(start, new() { [Hero] = [PlannedAction.Move(2, 1)] }, 18, 4);

        var reaction = round.Player.Ticks[0].Reactions!.Single();
        Assert.Null(reaction.ReactorId);
        Assert.Null(reaction.ReactorName);
        Assert.Equal(Hero, reaction.TriggerId);
        Assert.Null(reaction.Attack!.AttackerId);
        Assert.Equal("An unseen enemy hits Hero for 4 damage (HP: 20 → 16)", reaction.FeedText);
        Assert.Equal("Goblin's opportunity attack on Hero hits for 4 damage (HP: 20 → 16)", round.Gm.Ticks[0].Reactions!.Single().FeedText);
    }

    [Fact]
    public void ConditionsAndBlocks_FollowTheTarget()
    {
        // The goblin defends out of sight: its Guarded isn't the hero's business.
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Gob, "Goblin", 15, 1)]);
        var round = Play(start, new() { [Gob] = [PlannedAction.Defend()], [Hero] = [PlannedAction.Defend()] });

        Assert.Equal(2, round.Gm.Ticks[0].Conditions!.Count);
        Assert.Equal([Hero], round.Player.Ticks[0].Conditions!.Select(c => c.TargetId));
        Assert.Equal([Hero], round.Player.Ticks[0].Effects.Select(e => e.CombatantId));
    }

    [Fact]
    public void AnEnemysEscape_IsReportedOnlyToWhoSawIt()
    {
        // SPRINT_H2_2 E8
        var plans = new Dictionary<string, IReadOnlyList<PlannedAction>> { [Gob] = [PlannedAction.Escape()] };
        var seen = Play(new EncounterState(20, 3, [Party(Hero, "Hero", 16, 1), Enemy(Gob, "Goblin", 19, 1)]), plans);
        Assert.Equal("Goblin escapes off the map", Assert.Single(seen.Player.Ticks[0].Escapes!).FeedText);

        var unseen = Play(new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Gob, "Goblin", 19, 1)]), plans);
        Assert.Null(unseen.Player.Ticks[0].Escapes);
        Assert.Equal(new EscapeResultDto(Gob, "Goblin", null, "Goblin escapes off the map"), Assert.Single(unseen.Gm.Ticks[0].Escapes!));
        Assert.DoesNotContain(unseen.Player.UpdatedCombatants, c => c.Id == Gob);
    }

    [Fact]
    public void AnAllysCallOut_ReachesTheViewer_WithWhatItSaw()
    {
        // 3C.2, SPRINT_3C S2: the Ally sees the Goblin, the Hero doesn't; the Ally's report names it on the Hero's screen.
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1, vision: 2), Party(Ally, "Ally", 10, 1), Enemy(Gob, "Goblin", 13, 1)]);
        var round = Play(start, new() { [Ally] = [PlannedAction.CallOut()] });

        var call = Assert.Single(round.Player.Ticks[0].CallOuts!);
        Assert.Equal("Ally calls out: Goblin at (13, 1)", call.FeedText);
        Assert.Equal([new ReportedEnemyDto(Gob, "Goblin", new PositionDto(13, 1), "standing")], call.Reported);
        Assert.Equal(call.FeedText, round.Gm.Ticks[0].CallOuts!.Single().FeedText);
        // The report is the only thing the Hero learns about it.
        Assert.DoesNotContain(round.Player.UpdatedCombatants, c => c.Id == Gob);
    }

    [Fact]
    public void ACallOutThatSeesNothing_SaysSo_AndATickWithoutOneHasNone()
    {
        var start = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1, vision: 2), Enemy(Gob, "Goblin", 13, 1)]);
        var round = Play(start, new() { [Hero] = [PlannedAction.CallOut(), PlannedAction.Defend()] });

        Assert.Equal("Hero calls out: no enemies in sight", round.Player.Ticks[0].CallOuts!.Single().FeedText);
        Assert.Null(round.Gm.Ticks[1].CallOuts);
        Assert.Null(round.Player.Ticks[1].CallOuts);
    }

    [Fact]
    public void AnEnemysCallOut_IsOnlyAWarning_AndUnheardOutOfSight()
    {
        var seen = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Gob, "Goblin", 3, 1)]);
        var heard = Play(seen, new() { [Gob] = [PlannedAction.CallOut()] });
        var warning = Assert.Single(heard.Player.Ticks[0].CallOuts!);
        Assert.Equal("Goblin shouts a warning", warning.FeedText);
        Assert.Empty(warning.Reported);

        var unseen = new EncounterState(20, 3, [Party(Hero, "Hero", 0, 1), Enemy(Gob, "Goblin", 15, 1)]);
        var silent = Play(unseen, new() { [Gob] = [PlannedAction.CallOut()] });
        Assert.Null(silent.Player.Ticks[0].CallOuts);
        Assert.DoesNotContain("Goblin", Json(silent.Player));
    }
}
