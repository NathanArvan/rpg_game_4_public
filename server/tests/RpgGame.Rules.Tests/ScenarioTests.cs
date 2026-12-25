using System.Text.Json;
using System.Text.RegularExpressions;
using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

/// <summary>
/// Runs every <c>Scenarios/*.json</c> file through <see cref="RoundResolver"/>: one round, or several
/// in a row (<c>"rounds"</c>), each starting from the state the previous one left. Abilities come from
/// the scenario's own <c>"abilities"</c> block or the shared <c>Scenarios/library/abilities.json</c>,
/// conditions (3B.4) from its <c>"conditions"</c> block or <c>Scenarios/library/conditions.json</c>.
/// The file format is documented in <c>Scenarios/README.md</c>.
/// </summary>
public partial class ScenarioTests
{
    private static readonly string ScenarioDir = Path.Combine(AppContext.BaseDirectory, "Scenarios");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static TheoryData<string> Files()
    {
        var data = new TheoryData<string>();
        foreach (var path in Directory.EnumerateFiles(ScenarioDir, "*.json").Order(StringComparer.Ordinal))
            data.Add(Path.GetFileName(path));
        return data;
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Scenario(string file)
    {
        var scenario = Load(file);
        var (state, config) = BuildStart(scenario, file);
        var rounds = RoundsOf(scenario, file);

        var failures = new List<string>();
        var logs = new List<string>();
        for (int i = 0; i < rounds.Count; i++)
        {
            var round = rounds[i];
            var label = rounds.Count > 1 ? $"round {i + 1}" : "";
            var (plans, aiPlans) = BuildPlans(round.Plans, state, scenario.Combatants!, config, $"{file}{(label.Length > 0 ? " " + label : "")}");
            var dice = new ScriptedDice(round.Dice ?? []);

            var outcome = RoundResolver.Resolve(state, plans, dice, config);

            var expect = round.Expect ?? new ExpectDto();
            var roundFailures = Check(expect, outcome);
            CheckSightings(expect, state, outcome, roundFailures);
            CheckStats(state, outcome, config, roundFailures);
            CheckAiPlans(ExpectedAiPlans(expect.Plans, file), aiPlans, roundFailures);
            var log = EventLog(outcome);
            CheckEvents(expect.Events, log, roundFailures);
            if (dice.Remaining != 0)
                roundFailures.Add($"dice: {dice.Remaining} scripted roll(s) were never used");

            var prefix = label.Length > 0 ? label + ": " : "";
            failures.AddRange(roundFailures.Select(f => prefix + f));
            if (roundFailures.Count > 0)
                logs.Add($"what happened{(label.Length > 0 ? " in " + label : "")}:\n      " + string.Join("\n      ", log));
            state = outcome.Next;
        }

        Assert.True(failures.Count == 0,
            $"{file}: {scenario.Description}\n  - " + string.Join("\n  - ", failures) + "\n  " + string.Join("\n  ", logs));
    }

    /// <summary>
    /// Battle report numbers must add up in every scenario (SPRINT_H2_2B A1): each combatant's HP moves by exactly what it
    /// took and got back, damage dealt is damage taken, and healing done is healing received.
    /// </summary>
    private static void CheckStats(EncounterState start, RoundOutcome outcome, RulesConfig config, List<string> failures)
    {
        var stats = BattleStats.OfRound(start, outcome, config);
        foreach (var (id, s) in stats)
        {
            if (s.StartHp - s.DamageTaken + s.HealingReceived != s.EndHp)
                failures.Add($"stats: {id} went {s.StartHp} → {s.EndHp} HP, but took {s.DamageTaken} and was healed {s.HealingReceived}");
            if (s.D20Counts.Sum() != s.AttacksRolled) failures.Add($"stats: {id} has {s.D20Counts.Sum()} d20s for {s.AttacksRolled} rolls");
        }
        // Conditions a scenario starts someone with have no source, so nobody is credited for them.
        bool sourceless = outcome.PeriodicEffects.Any(p => p.SourceId is null);
        int dealt = stats.Values.Sum(s => s.DamageDealt + s.DamageToAllies), taken = stats.Values.Sum(s => s.DamageTaken);
        if (sourceless ? dealt > taken : dealt != taken) failures.Add($"stats: {dealt} damage dealt, {taken} taken");
        int done = stats.Values.Sum(s => s.HealingDone), received = stats.Values.Sum(s => s.HealingReceived);
        if (sourceless ? done > received : done != received) failures.Add($"stats: {done} healing done, {received} received");
        int falls = outcome.DefeatedThisRound.Count(id => stats[id].Falls == 0);
        if (falls > 0) failures.Add($"stats: {falls} combatant(s) fell without a fall counted");
    }

    /// <summary>The rounds to play: the "rounds" list, or the one round written at the top level.</summary>
    private static List<RoundDto> RoundsOf(ScenarioDto s, string file)
    {
        if (s.Rounds is null)
            return [new RoundDto { Plans = s.Plans, Dice = s.Dice, Expect = s.Expect }];
        if (s.Plans is not null || s.Dice is not null || s.Expect is not null)
            throw new InvalidDataException($"{file}: with \"rounds\", put 'plans', 'dice' and 'expect' inside each round, not at the top level");
        if (s.Rounds.Count == 0)
            throw new InvalidDataException($"{file}: 'rounds' must list at least one round");
        return s.Rounds;
    }

    [Fact]
    public void ScenarioFolder_IsNotEmpty() => Assert.NotEmpty(Files());

    // ----- Loading -----

    private static ScenarioDto Load(string file)
    {
        var json = File.ReadAllText(Path.Combine(ScenarioDir, file));
        return JsonSerializer.Deserialize<ScenarioDto>(json, JsonOptions)
            ?? throw new InvalidDataException($"{file}: empty scenario");
    }

    /// <summary>
    /// Shared ability definitions (<c>Scenarios/library/abilities.json</c>): test versions of the
    /// shipped abilities, so scenarios don't each paste the same block. They're owned by these tests
    /// and don't change when the server's abilities.json is retuned.
    /// </summary>
    private static readonly Lazy<Dictionary<string, AbilityDefinition>> Library = new(() =>
    {
        const string file = "library/abilities.json";
        var dto = JsonSerializer.Deserialize<LibraryDto>(File.ReadAllText(Path.Combine(ScenarioDir, file)), JsonOptions)
            ?? throw new InvalidDataException($"{file}: empty");
        return (dto.Abilities ?? []).ToDictionary(a => a.Id, a => ToAbility(a, file, ConditionLibrary.Value));
    });

    /// <summary>
    /// Shared condition definitions (<c>Scenarios/library/conditions.json</c>, 3B.4), same shape as the
    /// server's conditions.json. Owned by these tests, like the ability library.
    /// </summary>
    private static readonly Lazy<Dictionary<string, ConditionDefinition>> ConditionLibrary = new(() =>
    {
        const string file = "library/conditions.json";
        var dto = JsonSerializer.Deserialize<LibraryDto>(File.ReadAllText(Path.Combine(ScenarioDir, file)), JsonOptions)
            ?? throw new InvalidDataException($"{file}: empty");
        return (dto.Conditions ?? []).ToDictionary(c => c.Id, c => ToCondition(c, file));
    });

    /// <summary>
    /// Shared ley affinities (<c>Scenarios/library/affinities.json</c>, 3M.5), same shape as the server's
    /// <c>Ley/affinities.json</c>. Owned by these tests, like the ability library.
    /// </summary>
    private static readonly Lazy<Dictionary<string, AffinityDefinition>> AffinityLibrary = new(() =>
    {
        const string file = "library/affinities.json";
        var dto = JsonSerializer.Deserialize<LibraryDto>(File.ReadAllText(Path.Combine(ScenarioDir, file)), JsonOptions)
            ?? throw new InvalidDataException($"{file}: empty");
        return (dto.Affinities ?? []).ToDictionary(a => a.Id, ToAffinity);
    });

    private static AffinityDefinition ToAffinity(AffinityDto a)
    {
        var m = a.PerPower ?? new ModifiersDto();
        return new AffinityDefinition(a.Id, a.Name ?? a.Id, a.Description ?? "", ToModifiers(m, $"affinity {a.Id}"),
            m.CooldownReduction ?? 0, m.HealingDone ?? 0);
    }

    /// <summary>The starting state and rule constants. Plans, dice and checks are per round.</summary>
    private static (EncounterState, RulesConfig) BuildStart(ScenarioDto s, string file)
    {
        if (s.Combatants is not { Count: > 0 })
            throw new InvalidDataException($"{file}: 'combatants' must list at least one combatant");

        var grid = s.Grid ?? [20, 20];
        // The scenario's own definitions win over the shared library's (to test other numbers).
        var conditions = new Dictionary<string, ConditionDefinition>(ConditionLibrary.Value);
        foreach (var c in s.Conditions ?? [])
            conditions[c.Id] = ToCondition(c, file);
        conditions.TryAdd(RulesConfig.GuardedId, RulesConfig.DefaultGuarded);
        var abilities = new Dictionary<string, AbilityDefinition>(Library.Value);
        foreach (var a in s.Abilities ?? [])
            abilities[a.Id] = ToAbility(a, file, conditions);
        var affinities = new Dictionary<string, AffinityDefinition>(AffinityLibrary.Value);
        foreach (var a in s.Affinities ?? [])
            affinities[a.Id] = ToAffinity(a);
        var combatants = s.Combatants.Select(c =>
        {
            if (string.IsNullOrWhiteSpace(c.Id)) throw new InvalidDataException($"{file}: every combatant needs an 'id'");
            var hp = c.Hp ?? 20;
            var d = CombatProfile.Default;
            var profile = new CombatProfile(
                MaxHp: c.MaxHp ?? Math.Max(hp, 1),
                MovementRange: c.Move ?? d.MovementRange,
                Speed: c.Speed ?? d.Speed,
                MeleeAccuracy: c.MeleeAccuracy ?? d.MeleeAccuracy,
                RangedAccuracy: c.RangedAccuracy ?? d.RangedAccuracy,
                Dodge: c.Dodge ?? d.Dodge,
                BaseDamage: DamageDie.Parse(c.Damage ?? "d8"),
                MaxAp: c.MaxAp ?? d.MaxAp,
                CanBeDowned: c.Downs ?? false)
            {
                ConditionResist = c.ConditionResist ?? 0,
                OpportunityAttacks = c.OpportunityAttacks ?? true,
                VisionRange = c.Vision ?? RulesConfig.DefaultVisionRange,
                Perception = c.Perception ?? 0,
                Abilities = (c.Abilities ?? []).Select(id => abilities.TryGetValue(id, out var a) ? a
                    : throw new InvalidDataException($"{file}: combatant {c.Id} lists ability '{id}', which is neither in 'abilities' nor in Scenarios/library/abilities.json")).ToList(),
                Affinities = (c.LeyAffinities ?? []).Select(id => affinities.TryGetValue(id, out var a) ? a
                    : throw new InvalidDataException($"{file}: combatant {c.Id} lists ley affinity '{id}', which is neither in 'affinities' nor in Scenarios/library/affinities.json")).ToList(),
                AlwaysOn = (c.Traits ?? []).Select((t, i) => new TraitModifier(
                    t.Id ?? $"trait{i + 1}", t.Name ?? t.Id ?? $"Trait {i + 1}",
                    ToModifiers(t.Modifiers ?? new ModifiersDto(), $"{file}: combatant {c.Id} trait {i + 1}"),
                    ParseGate(t.Gate, $"{file}: combatant {c.Id} trait {i + 1} 'gate'"))).ToList(),
                // Trait hooks (SPRINT_H2_1 T5)
                ApCostOverrides = (c.ApCosts ?? []).ToDictionary(
                    kv => ParseActionType(kv.Key, $"{file}: combatant {c.Id} 'apCosts'"), kv => kv.Value),
                ChannelingPowerBonus = c.ChannelingPowerBonus ?? 0,
                AmbushAccuracyBonus = c.AmbushAccuracyBonus ?? 0,
                AmbushDamageBonus = c.AmbushDamageBonus ?? 0,
                Stamina = c.Stamina?.ToProfile(),
            };
            // "status" sets a starting status (3B.5); the older "defeated": true means dead.
            var status = c.Status is { } st ? ParseStatus(st, $"{file}: combatant {c.Id} 'status'")
                : c.Defeated == true ? CombatantStatus.Dead : CombatantStatus.Standing;
            return new CombatantState(
                c.Id,
                c.Name ?? c.Id,
                hp,
                profile,
                c.At is { } at ? Cell(at, $"{file}: combatant {c.Id} 'at'") : null,
                status,
                status == CombatantStatus.Downed ? c.Bleedout ?? RulesConfig.Default.BleedoutRounds : 0)
            {
                Team = c.Side ?? "",
                Hidden = c.Hidden ?? false,
                Stamina = c.Stamina?.Now,
                SteadyRounds = c.Stamina?.Steady ?? 0,
                Cooldowns = c.Cooldowns ?? [],
                Conditions = (c.Conditions ?? []).Select(cc => new ActiveCondition(
                    conditions.TryGetValue(cc.Id, out var def) ? def
                        : throw new InvalidDataException($"{file}: combatant {c.Id} has condition '{cc.Id}', which is neither in 'conditions' nor in Scenarios/library/conditions.json"),
                    cc.Rounds ?? 0)).ToList(),
            };
        }).ToList();

        var config = s.Config is null
            ? RulesConfig.Default
            : RulesConfig.Default with
            {
                MeleeReach = s.Config.MeleeReach ?? RulesConfig.Default.MeleeReach,
                BleedoutRounds = s.Config.BleedoutRounds ?? RulesConfig.Default.BleedoutRounds,
            };
        if (s.StaminaRules == true) config = config with { Stamina = StaminaRules.Default };

        BattleMap map;
        if (s.Terrain is { } terrain)
        {
            if (s.Grid is not null) throw new InvalidDataException($"{file}: give 'terrain' or 'grid', not both");
            try { map = BattleMap.Parse(terrain); }
            catch (FormatException ex) { throw new InvalidDataException($"{file}: {ex.Message}"); }
        }
        else map = BattleMap.Open(grid[0], grid[1]);
        if (s.Heights is { } heights)
        {
            try { map = map.WithHeights(heights); }
            catch (FormatException ex) { throw new InvalidDataException($"{file}: {ex.Message}"); }
        }
        if (s.LeyPoints is { Count: > 0 } ley)
            map = map.WithLeyPoints(ley.Select(l => ToLeyPoint(l, file)).ToList());
        foreach (var c in combatants)
            if (c.Position is { } p && !map.IsPassable(p))
                throw new InvalidDataException($"{file}: combatant {c.Id} stands at {p}, which is a wall or off the map");

        return (new EncounterState(map, combatants), config);
    }

    /// <summary>
    /// One round's plans, in the order written (plan order is meaningful to the resolver). "ai" plans
    /// are filled in by EnemyAi from the state at the start of that round.
    /// </summary>
    private static (Dictionary<string, IReadOnlyList<PlannedAction>> Plans, Dictionary<string, IReadOnlyList<PlannedAction>> AiPlans) BuildPlans(
        Dictionary<string, List<string>>? written, EncounterState state, List<CombatantDto> combatants, RulesConfig config, string where)
    {
        var plans = new Dictionary<string, IReadOnlyList<PlannedAction>>();
        var aiIds = new List<string>();
        foreach (var (id, queue) in written ?? [])
        {
            if (queue.Any(IsAi))
            {
                if (queue.Count != 1)
                    throw new InvalidDataException($"{where}: plan for {id}: \"ai\" must be the only entry");
                aiIds.Add(id);
                plans[id] = []; // placeholder keeps the combatant's place in plan order
                continue;
            }
            plans[id] = queue.Select(text => ParseAction(text, $"{where}: plan for {id}")).ToList();
        }

        var aiPlans = new Dictionary<string, IReadOnlyList<PlannedAction>>();
        if (aiIds.Count > 0)
        {
            var teams = combatants.ToDictionary(c => c.Id, c => c.Side ?? "party");
            aiPlans = EnemyAi.PlanRound(state, teams, aiIds, config);
            foreach (var id in aiIds)
                plans[id] = aiPlans.TryGetValue(id, out var queue) ? queue : [];
        }
        return (plans, aiPlans);
    }

    private static bool IsAi(string text) => text.Trim().Equals("ai", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, List<string>>? ExpectedAiPlans(Dictionary<string, JsonElement>? raw, string file) =>
        raw?.ToDictionary(kv => kv.Key, kv => kv.Value.ValueKind switch
        {
            JsonValueKind.String => [kv.Value.GetString()!],
            JsonValueKind.Array => kv.Value.EnumerateArray().Select(e => e.GetString()!).ToList(),
            _ => throw new InvalidDataException($"{file}: expect.plans.{kv.Key} must be an action string or a list of them"),
        });

    private static void CheckAiPlans(Dictionary<string, List<string>>? expected, Dictionary<string, IReadOnlyList<PlannedAction>> actual, List<string> failures)
    {
        foreach (var (id, texts) in expected ?? [])
        {
            var want = texts.Select(t => ParseAction(t, $"expect.plans.{id}")).ToList();
            var wanted = string.Join(", ", texts.Select(t => $"\"{t}\""));
            if (!actual.TryGetValue(id, out var got))
                failures.Add($"AI plan for {id}: expected [{wanted}], but {id} had no AI plan");
            else if (!got.SequenceEqual(want))
                failures.Add($"AI plan for {id}: expected [{wanted}], got [{string.Join(", ", got.Select(Describe))}]");
        }
    }

    private static string Describe(PlannedAction a) => a.Type switch
    {
        ActionType.Move => $"\"move {a.TargetCell!.Value.X},{a.TargetCell.Value.Y}\"",
        ActionType.Disengage => $"\"disengage {a.TargetCell!.Value.X},{a.TargetCell.Value.Y}\"",
        ActionType.MeleeAttack => $"\"melee {a.TargetCombatantId}\"",
        ActionType.RangedAttack => $"\"ranged {a.TargetCombatantId}\"",
        ActionType.Stabilize => $"\"stabilize {a.TargetCombatantId}\"",
        ActionType.CallOut => "\"call_out\"",
        ActionType.Escape => "\"escape\"",
        ActionType.Ability => $"\"ability {a.AbilityId}{(a.TargetCombatantIds is { } ids ? " " + string.Join(",", ids) : a.TargetCell is { } c ? $" {c.X},{c.Y}" : a.TargetCombatantId is null ? "" : " " + a.TargetCombatantId)}\"",
        _ => "\"defend\"",
    };

    [GeneratedRegex(@"^\s*(move|disengage)\s+(-?\d+)\s*,\s*(-?\d+)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex MoveRegex();

    [GeneratedRegex(@"^\s*(melee|ranged)\s+(\S+)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex AttackRegex();

    [GeneratedRegex(@"^\s*stabilize\s+(\S+)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex StabilizeRegex();

    /// <summary>"X,Y": an ability aimed at a cell (Dash).</summary>
    [GeneratedRegex(@"^(-?\d+),(-?\d+)$")]
    private static partial Regex CellRegex();

    /// <summary>"ability ID", "ability ID TARGET", "ability ID T1,T2" (several chosen targets) or "ability ID X,Y" (a cell) (3B.3).</summary>
    [GeneratedRegex(@"^\s*ability\s+(\S+)(?:\s+(\S+))?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex AbilityRegex();

    internal static PlannedAction ParseAction(string text, string where)
    {
        if (MoveRegex().Match(text) is { Success: true } m)
            return m.Groups[1].Value.Equals("move", StringComparison.OrdinalIgnoreCase)
                ? PlannedAction.Move(int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value))
                : PlannedAction.Disengage(int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
        if (AttackRegex().Match(text) is { Success: true } a)
            return a.Groups[1].Value.Equals("melee", StringComparison.OrdinalIgnoreCase)
                ? PlannedAction.Melee(a.Groups[2].Value)
                : PlannedAction.Ranged(a.Groups[2].Value);
        if (StabilizeRegex().Match(text) is { Success: true } st)
            return PlannedAction.Stabilize(st.Groups[1].Value);
        if (AbilityRegex().Match(text) is { Success: true } ab)
        {
            var target = ab.Groups[2].Success ? ab.Groups[2].Value : null;
            if (target is not null && CellRegex().Match(target) is { Success: true } cell)
                return PlannedAction.AbilityAt(ab.Groups[1].Value, int.Parse(cell.Groups[1].Value), int.Parse(cell.Groups[2].Value));
            return target is not null && target.Contains(',')
                ? new PlannedAction(ActionType.Ability, AbilityId: ab.Groups[1].Value, TargetCombatantIds: target.Split(','))
                : PlannedAction.Ability(ab.Groups[1].Value, target);
        }
        if (text.Trim().Equals("defend", StringComparison.OrdinalIgnoreCase))
            return PlannedAction.Defend();
        if (text.Trim().Equals("call_out", StringComparison.OrdinalIgnoreCase))
            return PlannedAction.CallOut();
        if (text.Trim().Equals("escape", StringComparison.OrdinalIgnoreCase))
            return PlannedAction.Escape();
        throw new FormatException(
            $"{where}: can't parse action \"{text}\". Use \"move X,Y\", \"disengage X,Y\", \"melee ID\", \"ranged ID\", \"stabilize ID\", \"ability ABILITY [TARGET[,TARGET…] | X,Y]\", \"call_out\", \"escape\" or \"defend\".");
    }

    /// <summary>An inline ability definition, in the same shape as the server's abilities.json (3B.3).</summary>
    private static AbilityDefinition ToAbility(AbilityDto a, string file, IReadOnlyDictionary<string, ConditionDefinition> conditions)
    {
        var where = $"{file}: ability {a.Id}";
        if (a.Target is null) throw new InvalidDataException($"{where}: 'target' is required");
        var targeting = new Targeting(
            Enum.Parse<TargetKind>(a.Target.Kind ?? "combatant", ignoreCase: true),
            Enum.Parse<TargetFilter>((a.Target.Filter ?? "enemy").Replace("_", ""), ignoreCase: true),
            a.Target.Range ?? 1, a.Target.Count, a.Target.IncludeSelf ?? false);
        var effects = ToEffects(a.Effects ?? [], a.Effects ?? [], where, conditions);
        var activation = Enum.Parse<AbilityActivation>(a.Activation ?? "active", ignoreCase: true);
        var trigger = a.Trigger is null ? null : new ReactionTrigger(
            Enum.Parse<TriggerKind>(a.Trigger.Kind.Replace("_", ""), ignoreCase: true),
            a.Trigger.Range,
            a.Trigger.AttackKind is null ? null : Enum.Parse<AttackKind>(a.Trigger.AttackKind, ignoreCase: true));
        if ((activation == AbilityActivation.Prepared) != (trigger is not null))
            throw new InvalidDataException($"{where}: a \"prepared\" ability needs a 'trigger', and only a prepared one takes one");
        var channeled = a.Channeled is { } ch
            ? new ChanneledEffects(ch.MinPower ?? 1, ch.Aspect,
                ToEffects(ch.Effects ?? [], [.. a.Effects ?? [], .. ch.Effects ?? []], $"{where} channeled", conditions))
            : null;
        if (a.RequiresChanneling == true && channeled is null)
            throw new InvalidDataException($"{where}: 'requiresChanneling' needs a 'channeled' block");
        return new AbilityDefinition(a.Id, a.Name ?? a.Id, a.Ap ?? 2, a.Cooldown ?? 0, a.Tags ?? [], targeting, effects,
            Activation: activation) { Trigger = trigger, Channeled = channeled, RequiresChanneling = a.RequiresChanneling ?? false, Stamina = a.Stamina };
    }

    /// <summary>Ability effects; <paramref name="all"/> is every effect of the ability (an apply_condition needs a hit when one attacks).</summary>
    private static List<AbilityEffect> ToEffects(
        List<EffectDto> list, List<EffectDto> all, string where, IReadOnlyDictionary<string, ConditionDefinition> conditions) =>
        list.Select<EffectDto, AbilityEffect>(e => e.Kind switch
        {
            "attack" => new AttackEffect(
                Enum.Parse<AttackKind>(e.Roll ?? "melee", ignoreCase: true),
                new DamageSpec(
                    e.Damage?.Die is null or "weapon" ? null : DamageDie.Parse(e.Damage.Die),
                    e.Damage?.Bonus ?? 0,
                    e.Damage?.Multiplier ?? 1,
                    e.Damage?.BonusIfMoved is { } m ? new MovedBonus(m.MinCells, m.Bonus) : null),
                e.AccuracyBonus ?? 0),
            "move" => new MoveEffect(
                Enum.Parse<MoveTo>(e.To ?? "cell", ignoreCase: true),
                e.MaxCells ?? 1,
                e.UsesMovementBudget ?? true,
                Disengage: e.Disengage ?? false),
            "heal" => new HealEffect(
                e.Amount?.Die is null ? null : DamageDie.Parse(e.Amount.Die),
                e.Amount?.Bonus ?? 0,
                e.CanRevive ?? true),
            "apply_condition" => new ApplyConditionEffect(
                conditions.TryGetValue(e.Condition ?? "", out var condition) ? condition
                    : throw new InvalidDataException($"{where}: condition '{e.Condition}' is neither in 'conditions' nor in Scenarios/library/conditions.json"),
                e.Duration ?? 0,
                // Like the server's catalog: needs a hit when the ability also attacks.
                e.RequiresHit ?? all.Any(x => x.Kind == "attack")),
            "modify_incoming" => new ModifyIncomingEffect(e.Dodge ?? 0),
            "redirect" => new RedirectEffect(),
            "hide" => new HideEffect(),
            "restore_stamina" => new RestoreStaminaEffect(e.Amount?.Bonus ?? 0),
            _ => throw new InvalidDataException($"{where}: unknown effect kind '{e.Kind}'"),
        }).ToList();

    /// <summary>A ley point, in the same shape as a map file's <c>leyPoints</c> entry (3M.5).</summary>
    private static LeyPointSpec ToLeyPoint(LeyPointDto l, string file)
    {
        var where = $"{file}: ley point {l.Id}";
        if (!Enum.TryParse<LeyShape>(l.Shape ?? "point", ignoreCase: true, out var shape))
            throw new InvalidDataException($"{where}: unknown shape '{l.Shape}'");
        if (l.Aspect is { } aspect && !RulesConfig.Aspects.Contains(aspect))
            throw new InvalidDataException($"{where}: unknown aspect '{aspect}'");
        return new LeyPointSpec(l.Id, shape, l.Power ?? 1, l.Aspect,
            l.At is { } at ? Cell(at, $"{where} 'at'") : null, l.Radius ?? 0,
            l.Path?.Select(p => Cell(p, $"{where} 'path'")).ToList());
    }

    /// <summary>An inline condition definition, in the same shape as the server's conditions.json (3B.4).</summary>
    private static ConditionDefinition ToCondition(ConditionDto c, string file)
    {
        var where = $"{file}: condition {c.Id}";
        return new ConditionDefinition(c.Id, c.Name ?? c.Id, c.Harmful ?? false, c.Tags ?? [], ToModifiers(c.Modifiers ?? new ModifiersDto(), where));
    }

    private static Modifiers ToModifiers(ModifiersDto m, string where) =>
        new(
            Accuracy: m.Accuracy ?? 0,
            Dodge: m.Dodge ?? 0,
            AttackKind: Enum.Parse<AttackKindFilter>(m.AttackKind ?? "any", ignoreCase: true),
            DamageDealt: m.DamageDealt ?? 0,
            DamageTaken: m.DamageTaken is { } t ? new DamageTakenModifier(t.Percent ?? 0, t.Flat ?? 0, t.Tags) : null,
            Movement: m.Movement ?? 0,
            Ap: m.Ap ?? 0,
            Periodic: m.Periodic is { } p
                ? new PeriodicEffect(Enum.Parse<PeriodicKind>(p.Kind ?? "damage", ignoreCase: true),
                    p.Die is null ? null : DamageDie.Parse(p.Die), p.Bonus ?? 0)
                : null,
            Blocks: (m.Blocks ?? []).Select(b => Enum.TryParse<BlockKind>(b, ignoreCase: true, out var k) ? k
                : throw new InvalidDataException($"{where}: unknown block '{b}'")).ToList());

    private static CombatantStatus ParseStatus(string text, string where) =>
        Enum.TryParse<CombatantStatus>(text, ignoreCase: true, out var status)
            ? status
            : throw new InvalidDataException($"{where}: \"{text}\" isn't a status. Use standing, downed, stable or dead.");

    private static GridPosition Cell(int[] xy, string where) => xy.Length == 2
        ? new GridPosition(xy[0], xy[1])
        : throw new InvalidDataException($"{where}: expected [x, y]");

    // ----- Checking -----

    /// <summary>
    /// <c>expect.seen</c> (per side, the enemies its members see at the end of the round) and <c>expect.sightings</c> (per
    /// viewer and enemy, every moment the viewer saw it), SPRINT_3C A2, through <see cref="RoundSightings"/>.
    /// </summary>
    private static void CheckSightings(ExpectDto e, EncounterState start, RoundOutcome o, List<string> failures)
    {
        if (e.Seen is null && e.Sightings is null) return;
        var sightings = RoundSightings.Build(start, o);

        foreach (var (side, expected) in e.Seen ?? [])
        {
            var sources = start.Combatants.Where(c => c.Team == side).Select(c => c.Id).ToList();
            var seen = start.Combatants
                .Where(c => c.Team != side && sightings.Seen(sources, c.Id, Moment.EndOfRound))
                .Select(c => c.Id);
            CompareSets($"seen by {side} (at end of round)", expected, seen, failures);
        }

        var moments = Enumerable.Range(0, sightings.TickCount).SelectMany(sightings.MomentsOf).Append(Moment.EndOfRound).ToList();
        foreach (var (viewer, targets) in e.Sightings ?? [])
            foreach (var (target, expected) in targets)
            {
                var actual = moments.Where(m => sightings.Seen([viewer], target, m)).Select(m => m.ToString()).ToList();
                if (!actual.SequenceEqual(expected))
                    failures.Add($"sightings of {target} by {viewer}: expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}]");
            }
    }

    private static List<string> Check(ExpectDto e, RoundOutcome o)
    {
        var failures = new List<string>();
        var final = o.Next.Combatants.ToDictionary(c => c.Id);

        if (e.Ticks is { } ticks && ticks != o.Ticks.Count)
            failures.Add($"ticks: expected {ticks}, got {o.Ticks.Count}");

        foreach (var (id, xy) in e.Positions ?? [])
        {
            var expected = Cell(xy, $"expect.positions.{id}");
            var actual = final.TryGetValue(id, out var c) ? c.Position : null;
            if (actual != expected)
                failures.Add($"position of {id}: expected {expected}, got {actual?.ToString() ?? "none"}");
        }

        foreach (var (id, cells) in e.Paths ?? [])
        {
            var expected = cells.Select(xy => Cell(xy, $"expect.paths.{id}")).ToList();
            var walked = new List<GridPosition>();
            foreach (var m in o.Ticks.SelectMany(t => t.Movements).Where(m => m.CombatantId == id))
                walked.AddRange(walked.Count > 0 && m.Path.Count > 0 && m.Path[0] == walked[^1] ? m.Path.Skip(1) : m.Path);
            if (!walked.SequenceEqual(expected))
                failures.Add($"path of {id}: expected {string.Join(" ", expected)}, got {(walked.Count == 0 ? "no move" : string.Join(" ", walked))}");
        }

        foreach (var (id, hp) in e.Hp ?? [])
        {
            var actual = final.TryGetValue(id, out var c) ? c.Hp : (int?)null;
            if (actual != hp)
                failures.Add($"hp of {id}: expected {hp}, got {actual?.ToString() ?? "unknown combatant"}");
        }

        foreach (var (id, stamina) in e.Stamina ?? [])
        {
            var actual = final.TryGetValue(id, out var c) ? c.Stamina : null;
            if (actual != stamina)
                failures.Add($"stamina of {id}: expected {stamina}, got {actual?.ToString() ?? "none"}");
        }

        if (e.Defeated is { } defeated)
            CompareSets("defeated (at end of round)", defeated, final.Values.Where(c => c.IsDefeated).Select(c => c.Id), failures);

        foreach (var (id, text) in e.Status ?? [])
        {
            var expected = ParseStatus(text, $"expect.status.{id}");
            var actual = final.TryGetValue(id, out var c) ? c.Status.ToString().ToLowerInvariant() : "unknown combatant";
            if (actual != expected.ToString().ToLowerInvariant())
                failures.Add($"status of {id}: expected {expected.ToString().ToLowerInvariant()}, got {actual}");
        }

        foreach (var (id, rounds) in e.Bleedout ?? [])
        {
            var actual = final.TryGetValue(id, out var c) ? c.BleedoutRoundsLeft : (int?)null;
            if (actual != rounds)
                failures.Add($"bleedout rounds left for {id}: expected {rounds}, got {actual?.ToString() ?? "unknown combatant"}");
        }

        if (e.Blocked is { } blocked)
            CompareSets("blocked movers", blocked.Select(Key),
                o.Ticks.SelectMany(t => t.Movements.Where(m => m.WasBlocked).Select(m => Key(t.Index + 1, m.CombatantId))), failures);

        if (e.Hits is { } hits)
            CompareSets("hits", hits.Select(Key),
                o.Ticks.SelectMany(t => t.Attacks.Where(a => a.Hit).Select(a => Key(t.Index + 1, a.AttackerId))), failures);

        foreach (var (id, expected) in e.Cooldowns ?? [])
        {
            var actual = final.TryGetValue(id, out var c) ? c.Cooldowns : null;
            string Show(IEnumerable<KeyValuePair<string, int>> m) =>
                "{" + string.Join(", ", m.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}: {kv.Value}")) + "}";
            if (actual is null)
                failures.Add($"cooldowns of {id}: unknown combatant");
            else if (Show(actual) != Show(expected))
                failures.Add($"cooldowns of {id}: expected {Show(expected)}, got {Show(actual)}");
        }

        if (e.AbilityUses is { } uses)
            CompareSets("ability uses", uses.Select(u => Key(u.Tick, $"{u.Id}:{u.Ability}" + (u.Wasted is { } w ? $"({w})" : ""))),
                o.Ticks.SelectMany(t => t.AbilityUses.Select(u => Key(t.Index + 1,
                    $"{u.CombatantId}:{u.AbilityId}" + (u.Wasted ? $"({Snake(u.WastedReason)})" : "")))), failures);

        foreach (var want in (e.AbilityUses ?? []).Where(u => u.Targets is not null))
        {
            var use = o.Ticks.ElementAtOrDefault(want.Tick - 1)?.AbilityUses
                .FirstOrDefault(u => u.CombatantId == want.Id && u.AbilityId == want.Ability);
            if (use is not null && !use.TargetIds.SequenceEqual(want.Targets!))
                failures.Add($"targets of {want.Id}'s {want.Ability} in tick {want.Tick}: expected [{string.Join(", ", want.Targets!)}], got [{string.Join(", ", use.TargetIds)}]");
        }

        foreach (var (id, expected) in e.Conditions ?? [])
        {
            var actual = final.TryGetValue(id, out var c) ? c.Conditions.ToDictionary(x => x.Id, x => x.RoundsLeft) : null;
            string Show(IEnumerable<KeyValuePair<string, int>> m) =>
                "{" + string.Join(", ", m.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}: {kv.Value}")) + "}";
            if (actual is null)
                failures.Add($"conditions of {id}: unknown combatant");
            else if (Show(actual) != Show(expected))
                failures.Add($"conditions of {id}: expected {Show(expected)}, got {Show(actual)}");
        }

        if (e.Heals is { } heals)
            CompareSets("heals", heals.Select(h => Key(h.Tick, HealKey(h.Id, h.Target, h.Amount, h.Revived, h.Wasted))),
                o.Ticks.SelectMany(t => t.Heals.Select(h => Key(t.Index + 1,
                    HealKey(h.HealerId, h.TargetId, h.Amount, h.Revived, h.Wasted ? Snake(h.WastedReason) : null)))), failures);

        if (e.Hidden is { } hidden)
            CompareSets("hidden at the end of the round", hidden, o.Next.Combatants.Where(c => c.Hidden).Select(c => c.Id), failures);
        if (e.Revived is { } revived)
            CompareSets("revived (back up at end of round)", revived, o.RevivedThisRound, failures);

        if (e.Wasted is { } wasted)
            CompareSets("wasted attacks", wasted.Select(Key),
                o.Ticks.SelectMany(t => t.Attacks.Where(a => a.Wasted).Select(a => Key(t.Index + 1, a.AttackerId))), failures);

        return failures;
    }

    private static string HealKey(string healer, string target, int amount, bool revived, string? wasted) =>
        $"{healer}>{target}" + (wasted is null ? $" +{amount}" : $"({wasted})") + (revived ? " revived" : "");

    private static string Key(TickRefDto r) => Key(r.Tick, r.Id ?? r.Attacker ?? "?");
    private static string Snake(WastedReason reason) =>
        Regex.Replace(reason.ToString(), "(?<!^)([A-Z])", "_$1").ToLowerInvariant();
    private static string Key(int tick, string id) => $"{id}@tick{tick}";

    private static void CompareSets(string what, IEnumerable<string> expected, IEnumerable<string> actual, List<string> failures)
    {
        var exp = expected.Order(StringComparer.Ordinal).ToList();
        var act = actual.Order(StringComparer.Ordinal).ToList();
        if (!exp.SequenceEqual(act))
            failures.Add($"{what}: expected [{string.Join(", ", exp)}], got [{string.Join(", ", act)}]");
    }

    // ----- Event log -----

    /// <summary>
    /// Everything the round did, one line per event, in resolution order: per tick (from 1) the ability
    /// uses, Defend's Guarded, moves, attacks, heals, effects and conditions, then the end of round.
    /// Lines use ids and wire-style reasons, e.g. "t1 Bruiser cleave G1: hit 5", "t2 Mira mend Hero: +6,
    /// revived", "t1 Kestrel mark Goblin: marked applied (1)", "t2 Goblin stunned: melee Hero blocked", "end Goblin burning: -3", "end Hero bleeds out", "end Goblin: marked expires". A new kind of outcome needs one line here to be checkable with
    /// <c>expect.events</c>. Printed whenever a scenario fails, so it doubles as an authoring aid.
    /// </summary>
    internal static List<string> EventLog(RoundOutcome o)
    {
        var log = new List<string>();
        foreach (var t in o.Ticks)
        {
            var at = $"t{t.Index + 1}";
            foreach (var b in t.Blocked)
                log.Add($"{at} {b.CombatantId} {b.ConditionId}: {Describe(b.Action).Trim('"')} blocked");
            foreach (var u in t.AbilityUses)
            {
                var targets = u.TargetIds.Count > 0 ? $" on {string.Join(",", u.TargetIds)}" : "";
                log.Add($"{at} {u.CombatantId} uses {u.AbilityId}{targets}{(u.Wasted ? $" ({Snake(u.WastedReason)})" : "")}{(u.StaminaRestored is { } r ? $" (+{r} stamina)" : "")}");
            }
            foreach (var w in t.Watching)
                log.Add($"{at} {w.CombatantId} prepares {w.AbilityId}");
            foreach (var c in t.Conditions.Where(c => c.AbilityId is null))
                log.Add(ConditionLine(at, c));
            foreach (var m in t.Movements)
            {
                var end = $"{m.FinalPosition.X},{m.FinalPosition.Y}";
                var by = (m.AbilityId is null ? "" : $" ({m.AbilityId})") + (m.Disengaging ? " (disengage)" : "");
                log.Add(m.WasBlocked ? $"{at} {m.CombatantId} moves to {end}{by} (blocked by {m.BlockedById})"
                    : m.Path.Count <= 1 ? $"{at} {m.CombatantId} stays at {end}{by}"
                    : $"{at} {m.CombatantId} moves to {end}{by}");
            }
            foreach (var r in t.Reactions.Where(r => r.Step == 0))
            {
                // Attack triggers (3B.6 PR 3) fire before the Attack phase rolls: no step, no attack of their own.
                var result = r.InterceptedFromId is { } from ? $"takes the attack on {from}"
                    : r.ReactionDodge != 0 ? $"+{r.ReactionDodge} dodge"
                    : "fires";
                log.Add($"{at} {r.ReactorId} {r.AbilityId} {r.TriggerId}: {result}");
            }
            foreach (var r in t.Reactions.Where(r => r.Step > 0))
            {
                var what = r.Kind == ReactionKind.Opportunity ? "opportunity" : r.AbilityId;
                var a = r.Attack;
                var result = a is null ? "fires" : AttackResult(a);
                var fell = a is { TargetDefeated: true } ? $", {a.TargetId} {a.TargetStatus.ToString().ToLowerInvariant()}" : "";
                log.Add($"{at} s{r.Step} {r.ReactorId} {what} {r.TriggerId}: {result}{fell}");
            }
            // The step a mover fell on is the reaction that dropped it: its path stops on the last free cell it passed
            // if it fell on an ally's cell (SPRINT_3M B2).
            foreach (var m in t.Movements.Where(m => m.StopReason == StopReason.Fell))
            {
                var step = t.Reactions.Where(r => r.Step > 0 && r.Attack is { TargetDefeated: true } a && a.TargetId == m.CombatantId)
                    .Select(r => r.Step).DefaultIfEmpty(m.Path.Count - 1).Max();
                log.Add($"{at} s{step} {m.CombatantId} falls");
            }
            foreach (var a in t.Attacks)
            {
                var what = a.AbilityId ?? (a.AttackType == ActionType.RangedAttack ? "ranged" : "melee");
                var result = AttackResult(a);
                var fell = a.TargetDefeated ? $", {a.TargetId} {a.TargetStatus.ToString().ToLowerInvariant()}" : "";
                var meant = a.InterceptedFromId is { } from ? $" (meant for {from})" : "";
                log.Add($"{at} {a.AttackerId} {what} {a.TargetId}{meant}: {result}{fell}");
            }
            foreach (var h in t.Heals)
            {
                var result = h.Wasted ? $"wasted {Snake(h.WastedReason)}"
                    : h.TargetStatus == CombatantStatus.Dead ? $"+{h.Amount}, too late"
                    : $"+{h.Amount}{(h.ChannelingHealing != 0 ? $" ({h.ChannelingHealing:+#;-#} channeling)" : "")}{(h.Revived ? ", revived" : "")}";
                log.Add($"{at} {h.HealerId} {h.AbilityId} {h.TargetId}: {result}");
            }
            foreach (var e in t.Effects)
                log.Add(e.Type == EffectType.Defend ? $"{at} {e.CombatantId} defends"
                    : e.Wasted ? $"{at} {e.CombatantId} stabilizes {e.TargetId}: wasted {Snake(e.WastedReason)}"
                    : $"{at} {e.CombatantId} stabilizes {e.TargetId}");
            foreach (var c in t.Conditions.Where(c => c.AbilityId is not null))
                log.Add(ConditionLine(at, c));
            // Hiding (3C PR 4): "t1 Goblin hides" / "t1 Goblin can't hide: seen by Hero"; reveals; spot checks at the end of the tick.
            foreach (var h in t.Hides)
                log.Add(h.Success ? $"{at} {h.CombatantId} hides" : $"{at} {h.CombatantId} can't hide: seen by {h.SeenById}");
            foreach (var r in t.Revealed)
                log.Add($"{at} {r.CombatantId} reveals itself");
            foreach (var sc in t.SpotChecks)
                log.Add(sc.Automatic ? $"{at} {sc.HiddenId} spotted by {sc.SpotterId} (adjacent)"
                    : sc.Success ? $"{at} {sc.SpotterId} spots {sc.HiddenId}: {sc.Total} ≥ {RulesConfig.SpotDifficulty}"
                    : $"{at} {sc.SpotterId} fails to spot {sc.HiddenId}: {sc.Total} < {RulesConfig.SpotDifficulty}");
            // Escape (H2.2): "t1 Goblin escapes" / "t1 Goblin escapes: wasted fell".
            foreach (var e in t.Escapes)
                log.Add($"{at} {e.CombatantId} escapes{(e.Success ? "" : $": wasted {Snake(e.WastedReason)}")}");
            // Stamina rules: "t1 Hero stamina 12 to 9", "t1 Hero stamina 2 to -1, staggered".
            foreach (var s in t.Stamina)
                log.Add($"{at} {s.CombatantId} stamina {s.Before} to {s.After}{(s.Staggered ? ", staggered" : s.Winded ? ", winded" : "")}");
            // Call Out (3C PR 3): "t2 Scout calls out: Goblin 4,1, Ogre 6,2 (downed)" / "t2 Scout calls out: nothing".
            foreach (var c in t.CallOuts)
                log.Add($"{at} {c.CallerId} calls out: " + (c.Reported.Count == 0 ? "nothing" : string.Join(", ", c.Reported.Select(r =>
                    $"{r.CombatantId} {r.Position.X},{r.Position.Y}" + (r.Status == CombatantStatus.Standing ? "" : $" ({r.Status.ToString().ToLowerInvariant()})")))));
        }
        foreach (var p in o.PeriodicEffects)
        {
            var amount = p.Kind == PeriodicKind.Heal ? $"+{p.Amount}" : $"-{p.Amount}";
            var changed = p.ConditionDamage != 0 ? $" ({p.ConditionDamage:+#;-#} conditions)" : "";
            var fell = p.Fell ? $", {p.CombatantId} {p.Status.ToString().ToLowerInvariant()}" : "";
            log.Add($"end {p.CombatantId} {p.ConditionId}: {amount}{changed}{fell}");
        }
        foreach (var b in o.EndOfRound)
            log.Add(b.Died ? $"end {b.CombatantId} bleeds out" : $"end {b.CombatantId} bleeds, {b.RoundsLeft} left");
        foreach (var x in o.ExpiredConditions)
            log.Add($"end {x.CombatantId}: {x.ConditionId} expires");
        foreach (var u in o.UnusedReactions)
            log.Add($"end {u.CombatantId}: {u.AbilityId} unused");
        foreach (var r in o.StaminaRecovered)
            log.Add($"end {r.CombatantId} stamina +{r.Amount} to {r.After}");
        return log;
    }

    private static TraitGate ParseGate(string? gate, string where) => gate switch
    {
        null or "always" => TraitGate.Always,
        "below_half_hp" => TraitGate.BelowHalfHp,
        _ => throw new InvalidDataException($"{where}: '{gate}' isn't a gate (always, below_half_hp)"),
    };

    /// <summary>A basic action type by its plan word ("stabilize", "disengage", …), for 'apCosts'.</summary>
    private static ActionType ParseActionType(string type, string where) => type switch
    {
        "move" => ActionType.Move,
        "disengage" => ActionType.Disengage,
        "melee" => ActionType.MeleeAttack,
        "ranged" => ActionType.RangedAttack,
        "defend" => ActionType.Defend,
        "stabilize" => ActionType.Stabilize,
        "call_out" => ActionType.CallOut,
        "escape" => ActionType.Escape,
        _ => throw new InvalidDataException($"{where}: '{type}' isn't a basic action (move, disengage, melee, ranged, defend, stabilize, call_out, escape)"),
    };

    private static string AttackResult(AttackOutcome a)
    {
        var result = a.Wasted ? $"wasted {Snake(a.WastedReason)}"
            : a.Defended == DefenceResult.Dodged ? "dodged"
            : a.Defended == DefenceResult.Blocked ? $"blocked, {a.Damage} through"
            : !a.Hit ? "miss"
            : a.FinishingBlow ? "finishing blow"
            : a.MoveBonus > 0 ? $"hit {a.Damage} (+{a.MoveBonus} moved)"
            : $"hit {a.Damage}";
        if (a.Hit && a.ConditionDamage != 0)
            result += $" ({a.ConditionDamage:+#;-#} conditions)";
        if (a.Hit && a.ChannelingDamage != 0)
            result += $" ({a.ChannelingDamage:+#;-#} channeling)";
        if (a.Hit && a.TraitDamage != 0)
            result += $" ({a.TraitDamage:+#;-#} {a.TraitDamageName})"; // SPRINT_H2_1 T4
        if (a.Roll is { TraitAccuracy: not 0 } ta)
            result += $" ({ta.TraitAccuracy:+#;-#} {ta.TraitAccuracyName} to hit)";
        if (a.Roll is { TraitDodge: not 0 } td)
            result += $" ({td.TraitDodge:+#;-#} {td.TraitDodgeName} dodge)";
        if (a.Roll is { HeightAccuracy: > 0 } roll)
            result += $" (+{roll.HeightAccuracy} high ground)"; // on a hit or a miss: it's part of the roll (SPRINT_3M M22)
        if (a.Roll is { AmbushAccuracy: > 0 } ambush)
            result += $" (+{ambush.AmbushAccuracy} ambush)"; // SPRINT_3C H6
        if (a.Hit && a.AmbushDamage != 0)
            result += $" (+{a.AmbushDamage} ambush damage)"; // SPRINT_H2_1 T8
        if (a.WindedDamage != 0)
            result += $" (+{a.WindedDamage} winded)"; // SPRINT_STAMINA_PROTOTYPE T5
        return result;
    }

    /// <summary>"t1 Kestrel mark Goblin: marked applied (1)": rounds left in brackets; Defend's Guarded reads "defend".</summary>
    private static string ConditionLine(string at, ConditionOutcome c)
    {
        var result = c.Result switch
        {
            ConditionResultKind.Wasted => $"wasted {Snake(c.WastedReason)}",
            ConditionResultKind.Resisted => "resisted",
            _ => $"{c.Result.ToString().ToLowerInvariant()} ({c.RoundsLeft})",
        };
        return $"{at} {c.SourceId} {c.AbilityId ?? "defend"} {c.TargetId}: {c.ConditionId} {result}";
    }

    /// <summary>Every expected line must appear in the log, in the order listed (other lines may come between).</summary>
    private static void CheckEvents(List<string>? expected, List<string> log, List<string> failures)
    {
        if (expected is null) return;
        int from = 0;
        foreach (var line in expected)
        {
            int found = log.FindIndex(from, l => l == line.Trim());
            if (found >= 0) { from = found + 1; continue; }
            failures.Add(log.Contains(line.Trim())
                ? $"events: \"{line}\" happened, but not in the order listed"
                : $"events: expected \"{line}\", which didn't happen");
            return;
        }
    }

    // ----- File format -----

    private sealed class ScenarioDto
    {
        public string? Description { get; set; }
        public int[]? Grid { get; set; }
        /// <summary>The map's terrain rows (SPRINT_3M M24), as in a map file: '.' floor, '#' wall. Replaces 'grid'.</summary>
        public List<string>? Terrain { get; set; }
        /// <summary>Height rows (SPRINT_3M M21), as in a map file: one digit 0–9 per cell, the map's size. Optional (flat).</summary>
        public List<string>? Heights { get; set; }
        public List<CombatantDto>? Combatants { get; set; }
        public Dictionary<string, List<string>>? Plans { get; set; }
        public int[]? Dice { get; set; }
        public ConfigDto? Config { get; set; }
        /// <summary>Plays the scenario with the stamina rules (SPRINT_STAMINA_PROTOTYPE).</summary>
        public bool? StaminaRules { get; set; }
        public ExpectDto? Expect { get; set; }
        /// <summary>Ability definitions combatants can list (3B.3), same shape as abilities.json. They override the shared library.</summary>
        public List<AbilityDto>? Abilities { get; set; }
        /// <summary>Several rounds in a row, each with its own plans, dice and expect (instead of the top-level ones).</summary>
        public List<RoundDto>? Rounds { get; set; }
        /// <summary>Condition definitions (3B.4), same shape as conditions.json. They override the shared library.</summary>
        public List<ConditionDto>? Conditions { get; set; }
        /// <summary>Ley points (3M.5), as in a map file.</summary>
        public List<LeyPointDto>? LeyPoints { get; set; }
        /// <summary>Ley affinity definitions (3M.5), same shape as Ley/affinities.json. They override the shared library.</summary>
        public List<AffinityDto>? Affinities { get; set; }
    }

    private sealed class LeyPointDto
    {
        public string Id { get; set; } = "";
        public string? Shape { get; set; }
        public int[]? At { get; set; }
        public int? Radius { get; set; }
        public List<int[]>? Path { get; set; }
        public int? Power { get; set; }
        public string? Aspect { get; set; }
    }

    private sealed class AffinityDto
    {
        public string Id { get; set; } = "";
        public string? Name { get; set; }
        public string? Description { get; set; }
        public ModifiersDto? PerPower { get; set; }
    }

    private sealed class ChanneledDto
    {
        public int? MinPower { get; set; }
        public string? Aspect { get; set; }
        public List<EffectDto>? Effects { get; set; }
    }

    private sealed class RoundDto
    {
        public string? Description { get; set; }
        public Dictionary<string, List<string>>? Plans { get; set; }
        public int[]? Dice { get; set; }
        public ExpectDto? Expect { get; set; }
    }

    private sealed class LibraryDto
    {
        public List<AbilityDto>? Abilities { get; set; }
        public List<ConditionDto>? Conditions { get; set; }
        public List<AffinityDto>? Affinities { get; set; }
    }

    private sealed class ConditionDto
    {
        public string Id { get; set; } = "";
        public string? Name { get; set; }
        public bool? Harmful { get; set; }
        public List<string>? Tags { get; set; }
        public ModifiersDto? Modifiers { get; set; }
    }

    private sealed class ModifiersDto
    {
        public int? Accuracy { get; set; }
        public int? Dodge { get; set; }
        public string? AttackKind { get; set; }
        public int? DamageDealt { get; set; }
        public DamageTakenDto? DamageTaken { get; set; }
        public int? Movement { get; set; }
        public int? Ap { get; set; }
        public PeriodicDto? Periodic { get; set; }
        public List<string>? Blocks { get; set; }
        /// <summary>Affinities only (3M.5): rounds off a cooldown per power.</summary>
        public int? CooldownReduction { get; set; }
        /// <summary>Affinities only (3M.5): healing added to each heal effect per power.</summary>
        public int? HealingDone { get; set; }
    }

    private sealed class DamageTakenDto
    {
        public int? Percent { get; set; }
        public int? Flat { get; set; }
        public List<string>? Tags { get; set; }
    }

    private sealed class PeriodicDto
    {
        public string? Kind { get; set; }
        public string? Die { get; set; }
        public int? Bonus { get; set; }
    }

    private sealed class ActiveConditionDto
    {
        public string Id { get; set; } = "";
        /// <summary>Full rounds it lasts after the current one (0 = until the end of this round).</summary>
        public int? Rounds { get; set; }
    }

    private sealed class AbilityDto
    {
        public string Id { get; set; } = "";
        public string? Name { get; set; }
        public int? Ap { get; set; }
        public int? Cooldown { get; set; }
        public List<string>? Tags { get; set; }
        public TargetDto? Target { get; set; }
        public List<EffectDto>? Effects { get; set; }
        /// <summary>"active" (default) or "prepared" (3B.6).</summary>
        public string? Activation { get; set; }
        /// <summary>A prepared ability's trigger (3B.6).</summary>
        public TriggerDto? Trigger { get; set; }
        /// <summary>Effects it gains while Channeling (3M.5).</summary>
        public ChanneledDto? Channeled { get; set; }
        /// <summary>Only does anything while Channeling (3M.5).</summary>
        public bool? RequiresChanneling { get; set; }
        /// <summary>{ cost, impact, skipConditions }, stamina rules only.</summary>
        public AbilityStamina? Stamina { get; set; }
    }

    private sealed class StaminaDto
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
        /// <summary>Stamina at the start (default: full).</summary>
        public int? Now { get; set; }
        /// <summary>Rounds it can't be Staggered, this one included.</summary>
        public int? Steady { get; set; }

        public StaminaProfile ToProfile() => new(Max ?? 12, Defence ?? 12, Enum.Parse<DefenceKind>(Kind ?? "dodge", ignoreCase: true),
            DodgeCost ?? 2, BlockValue ?? 0, BlocksRanged ?? false, Poise ?? 0, Armour ?? 0, Impact ?? 2);
    }

    private sealed class TriggerDto
    {
        public string Kind { get; set; } = "";
        public int? Range { get; set; }
        public string? AttackKind { get; set; }
    }

    private sealed class TargetDto
    {
        public string? Kind { get; set; }
        public string? Filter { get; set; }
        public int? Range { get; set; }
        public int? Count { get; set; }
        public bool? IncludeSelf { get; set; }
    }

    private sealed class EffectDto
    {
        public string? Kind { get; set; }
        public string? Roll { get; set; }
        public int? AccuracyBonus { get; set; }
        public DamageDto? Damage { get; set; }
        /// <summary>Heal: die + bonus.</summary>
        public DamageDto? Amount { get; set; }
        /// <summary>Heal: brings a Downed or Stable target back up (default true).</summary>
        public bool? CanRevive { get; set; }
        /// <summary>Move: "cell" or "target".</summary>
        public string? To { get; set; }
        public int? MaxCells { get; set; }
        public bool? UsesMovementBudget { get; set; }
        /// <summary>Move: provokes no opportunity attacks (3B.6).</summary>
        public bool? Disengage { get; set; }
        /// <summary>apply_condition: the condition id, its duration and whether it needs a hit (3B.4).</summary>
        public string? Condition { get; set; }
        public int? Duration { get; set; }
        public bool? RequiresHit { get; set; }
        /// <summary>modify_incoming: extra Dodge against the attacks that set it off (3B.6 PR 3, Parry).</summary>
        public int? Dodge { get; set; }
    }

    private sealed class MovedBonusDto
    {
        public int MinCells { get; set; }
        public int Bonus { get; set; }
    }

    private sealed class DamageDto
    {
        public string? Die { get; set; }
        public int? Bonus { get; set; }
        public int? Multiplier { get; set; }
        public MovedBonusDto? BonusIfMoved { get; set; }
    }

    private sealed class CombatantDto
    {
        /// <summary>Stamina values (stamina rules only).</summary>
        public StaminaDto? Stamina { get; set; }
        public string Id { get; set; } = "";
        public string? Name { get; set; }
        public int? Hp { get; set; }
        public int? MaxHp { get; set; }
        public int? Speed { get; set; }
        public int? Move { get; set; }
        public int? MaxAp { get; set; }
        public int? MeleeAccuracy { get; set; }
        public int? RangedAccuracy { get; set; }
        public int? Dodge { get; set; }
        public string? Damage { get; set; }
        public int[]? At { get; set; }
        public bool? Defeated { get; set; }
        public string? Side { get; set; }
        /// <summary>Goes Downed at 0 HP instead of dying (3B.5).</summary>
        public bool? Downs { get; set; }
        /// <summary>Starting status: standing, downed, stable or dead.</summary>
        public string? Status { get; set; }
        /// <summary>Starting bleedout rounds left, when status is downed.</summary>
        public int? Bleedout { get; set; }
        /// <summary>Ability ids from the scenario's 'abilities' block (3B.3).</summary>
        public List<string>? Abilities { get; set; }
        /// <summary>Abilities already on cooldown at the start of the round: id → rounds left.</summary>
        public Dictionary<string, int>? Cooldowns { get; set; }
        /// <summary>Conditions at the start of the round (3B.4).</summary>
        public List<ActiveConditionDto>? Conditions { get; set; }
        /// <summary>Percent chance (0–100) to resist a harmful condition from an enemy (3B.4 PR 2).</summary>
        public int? ConditionResist { get; set; }
        /// <summary>Makes passive opportunity attacks (3B.6; default true).</summary>
        public bool? OpportunityAttacks { get; set; }
        /// <summary>Vision range in cells (3C; default 8). Doesn't change how a round resolves.</summary>
        public int? Vision { get; set; }
        /// <summary>Spotting bonus (3C.3; default 0).</summary>
        public int? Perception { get; set; }
        /// <summary>Starts the round Hidden from its enemies (3C.3).</summary>
        public bool? Hidden { get; set; }
        /// <summary>Ley affinity ids (3M.5) from the scenario's 'affinities' block or the library.</summary>
        public List<string>? LeyAffinities { get; set; }
        /// <summary>Always-on trait modifiers (H2.1, SPRINT_H2_1 T3): <c>{ "name": "Last Stand", "modifiers": { … } }</c>.</summary>
        public List<TraitDto>? Traits { get; set; }
        /// <summary>Trait hook (SPRINT_H2_1 T6): AP costs of basic actions for this combatant, <c>{ "stabilize": 1 }</c>.</summary>
        public Dictionary<string, int>? ApCosts { get; set; }
        /// <summary>Trait hook (T7): added to the power of a ley cell it Channels, at most 4.</summary>
        public int? ChannelingPowerBonus { get; set; }
        /// <summary>Trait hook (T8): extra accuracy attacking from hiding.</summary>
        public int? AmbushAccuracyBonus { get; set; }
        /// <summary>Trait hook (T8): extra damage attacking from hiding.</summary>
        public int? AmbushDamageBonus { get; set; }
    }

    private sealed class TraitDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public ModifiersDto? Modifiers { get; set; }
        /// <summary>"always" (default) or "below_half_hp" (SPRINT_H2_1 T3, Bloodlust).</summary>
        public string? Gate { get; set; }
    }

    private sealed class ConfigDto
    {
        public int? MeleeReach { get; set; }
        public int? BleedoutRounds { get; set; }
    }

    private sealed class ExpectDto
    {
        /// <summary>Stamina after the round, its recovery included.</summary>
        public Dictionary<string, int>? Stamina { get; set; }
        public int? Ticks { get; set; }
        public Dictionary<string, int[]>? Positions { get; set; }
        /// <summary>The cells each mover walked this round, start first, all its moves joined (SPRINT_3M M24).</summary>
        public Dictionary<string, List<int[]>>? Paths { get; set; }
        /// <summary>Per side, the exact set of enemies its members see at the end of the round (3C).</summary>
        public Dictionary<string, List<string>>? Seen { get; set; }
        /// <summary>Per viewer, per enemy: every moment the viewer saw it ("t1 start", "t1 step 2", "t1 attack", "end of round"), 3C.</summary>
        public Dictionary<string, Dictionary<string, List<string>>>? Sightings { get; set; }
        public Dictionary<string, int>? Hp { get; set; }
        public List<string>? Defeated { get; set; }
        /// <summary>Status at the end of the round, per combatant (3B.5).</summary>
        public Dictionary<string, string>? Status { get; set; }
        /// <summary>Bleedout rounds left at the end of the round, per combatant.</summary>
        public Dictionary<string, int>? Bleedout { get; set; }
        public List<TickRefDto>? Blocked { get; set; }
        public List<TickRefDto>? Hits { get; set; }
        public List<TickRefDto>? Wasted { get; set; }
        /// <summary>AI plans: one action string, or a list of them for a multi-action queue.</summary>
        public Dictionary<string, JsonElement>? Plans { get; set; }
        /// <summary>Cooldowns at the end of the round, per combatant (exact map; {} = none) (3B.3).</summary>
        public Dictionary<string, Dictionary<string, int>>? Cooldowns { get; set; }
        /// <summary>The exact set of ability activations (3B.3).</summary>
        public List<AbilityUseDto>? AbilityUses { get; set; }
        /// <summary>The exact set of heals (3B.3).</summary>
        public List<HealDto>? Heals { get; set; }
        /// <summary>Conditions at the end of the round, per combatant: id → rounds left (exact map; {} = none) (3B.4).</summary>
        public Dictionary<string, Dictionary<string, int>>? Conditions { get; set; }
        /// <summary>The exact set of combatants who were down at the start and are standing at the end.</summary>
        public List<string>? Revived { get; set; }
        /// <summary>The exact set of combatants Hidden at the end of the round (3C.3).</summary>
        public List<string>? Hidden { get; set; }
        /// <summary>Lines of the event log (see <see cref="EventLog"/>) that must happen, in this order.</summary>
        public List<string>? Events { get; set; }
    }

    private sealed class HealDto
    {
        public int Tick { get; set; }
        /// <summary>The healer.</summary>
        public string Id { get; set; } = "";
        public string Target { get; set; } = "";
        /// <summary>HP rolled (die + bonus), before the MaxHp cap. Ignored for a wasted heal.</summary>
        public int Amount { get; set; }
        public bool Revived { get; set; }
        /// <summary>Why it was wasted ("out_of_range", "target_defeated", …), if it was.</summary>
        public string? Wasted { get; set; }
    }

    private sealed class AbilityUseDto
    {
        public int Tick { get; set; }
        public string Id { get; set; } = "";
        public string Ability { get; set; } = "";
        /// <summary>Why the activation itself was refused ("on_cooldown", "not_in_loadout"), if it was.</summary>
        public string? Wasted { get; set; }
        /// <summary>If given, the use's targets in order (for an auto ability, the ones it found).</summary>
        public List<string>? Targets { get; set; }
    }

    private sealed class TickRefDto
    {
        public int Tick { get; set; }
        public string? Id { get; set; }
        public string? Attacker { get; set; }
    }
}
