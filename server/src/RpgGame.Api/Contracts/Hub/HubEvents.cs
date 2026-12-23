namespace RpgGame.Api.Contracts.Hub;

public static class HubEvents
{
    public static class Events
    {
        public const string PlayerPresenceChanged  = nameof(PlayerPresenceChanged);
        public const string EncounterStarted       = nameof(EncounterStarted);
        public const string PlanningPhaseStarted   = nameof(PlanningPhaseStarted);
        public const string PlayerLockedIn         = nameof(PlayerLockedIn);
        public const string AllLockedIn            = nameof(AllLockedIn);
        public const string ActionRejected         = nameof(ActionRejected);
        public const string CombatantDefeated      = nameof(CombatantDefeated);
        public const string EncounterEnded         = nameof(EncounterEnded);
        public const string ResolutionCompleted    = nameof(ResolutionCompleted);
        public const string MonsterAdded           = nameof(MonsterAdded);
    }

    public static class Methods
    {
        public const string JoinSession       = nameof(JoinSession);
        public const string StartEncounter    = nameof(StartEncounter);
        public const string PlanAction        = nameof(PlanAction);
        public const string LockIn            = nameof(LockIn);
        public const string ForceResolve      = nameof(ForceResolve);
        public const string AddMonster        = nameof(AddMonster);
        public const string PlanEnemyAction   = nameof(PlanEnemyAction);
        public const string LockInEnemies     = nameof(LockInEnemies);
        public const string GetQuickBattlePresets = nameof(GetQuickBattlePresets);
        public const string StartQuickBattle  = nameof(StartQuickBattle);
        public const string AbandonEncounter  = nameof(AbandonEncounter);
        public const string RejoinSession     = nameof(RejoinSession);
    }
}
