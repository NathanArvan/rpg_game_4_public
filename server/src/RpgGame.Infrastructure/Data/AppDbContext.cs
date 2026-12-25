using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Identity;
using System.Text.Json;

namespace RpgGame.Infrastructure.Data;

public class AppDbContext : IdentityDbContext<AppUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<CampaignMember> CampaignMembers => Set<CampaignMember>();
    public DbSet<GameSession> GameSessions => Set<GameSession>();
    public DbSet<Character> Characters => Set<Character>();
    public DbSet<Encounter> Encounters => Set<Encounter>();
    public DbSet<EncounterCombatant> EncounterCombatants => Set<EncounterCombatant>();
    public DbSet<GameEvent> GameEvents => Set<GameEvent>();
    public DbSet<EncounterRoundStats> EncounterRoundStats => Set<EncounterRoundStats>();
    public DbSet<BattleReport> BattleReports => Set<BattleReport>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<CampaignMember>(e =>
        {
            e.HasIndex(m => new { m.CampaignId, m.UserId }).IsUnique();
            e.HasOne(m => m.Campaign)
             .WithMany(c => c.Members)
             .HasForeignKey(m => m.CampaignId);
            e.HasOne<AppUser>()
             .WithMany()
             .HasForeignKey(m => m.UserId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<GameSession>(e =>
        {
            e.HasIndex(s => s.JoinCode).IsUnique();
            e.HasOne(s => s.Campaign)
             .WithMany(c => c.Sessions)
             .HasForeignKey(s => s.CampaignId);
        });

        builder.Entity<Character>(e =>
        {
            e.HasKey(c => c.Id);
            e.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(c => c.ClassId).HasDefaultValue("vanguard");
            // Level → option id (H2.1, SPRINT_H2_1 P1), as a JSON object: owned JSON types can't hold a dictionary.
            e.Property(c => c.Choices)
             .HasColumnType("jsonb")
             .HasDefaultValueSql("'{}'::jsonb")
             .HasConversion(
                 v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                 v => JsonSerializer.Deserialize<Dictionary<int, string>>(v, (JsonSerializerOptions?)null) ?? new Dictionary<int, string>(),
                 new ValueComparer<Dictionary<int, string>>(
                     (a, b) => a!.Count == b!.Count && !a.Except(b).Any(),
                     v => v.Aggregate(0, (h, kv) => HashCode.Combine(h, kv.Key, kv.Value)),
                     v => new Dictionary<int, string>(v)));
        });

        builder.Entity<Encounter>(e =>
        {
            e.Property(enc => enc.Status).HasConversion<string>();
            e.HasOne(enc => enc.GameSession).WithMany()
             .HasForeignKey(enc => enc.GameSessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(enc => enc.GameSessionId)
             .HasFilter("\"Status\" = 'Active'").IsUnique();
        });

        builder.Entity<EncounterCombatant>(e =>
        {
            e.HasOne(c => c.Encounter).WithMany(enc => enc.Combatants)
             .HasForeignKey(c => c.EncounterId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Restrict);
            // A deleted character leaves its past combatant rows behind, unlinked (H2.1 P2); an active one can't be deleted.
            e.HasOne<Character>().WithMany().HasForeignKey(c => c.CharacterId).OnDelete(DeleteBehavior.SetNull);
            e.OwnsOne(c => c.Profile, p =>
            {
                p.ToJson();
                // Ability loadout snapshot (3B.3), nested in the same JSON column.
                p.OwnsMany(v => v.Abilities, a =>
                {
                    a.OwnsOne(x => x.Target);
                    a.OwnsOne(x => x.Stamina); // stamina prototype
                    a.OwnsOne(x => x.Trigger); // prepared reactions (3B.6)
                    a.OwnsMany(x => x.Effects, ConfigureEffect);
                    // Channeled effects (3M.5): extra effects while Channeling, the same shape as the ability's own.
                    a.OwnsOne(x => x.Channeled, ch => ch.OwnsMany(x => x.Effects, ConfigureEffect));
                });
                // Ley affinities (3M.5), copied in like the loadout.
                p.OwnsMany(v => v.LeyAffinities, la => la.OwnsOne(x => x.PerPower, ConfigureModifiers));
                // Class traits (H2.1): always-on ones carry their modifiers.
                p.OwnsMany(v => v.Traits, t => t.OwnsOne(x => x.Modifiers, ConfigureModifiers));
                // Trait hooks (H2.1 T6): basic actions with their own AP cost.
                p.OwnsMany(v => v.ApCosts);
                p.OwnsOne(v => v.Stamina); // stamina prototype
            });
        });

        builder.Entity<GameEvent>(e =>
        {
            e.HasOne(ge => ge.Encounter).WithMany()
             .HasForeignKey(ge => ge.EncounterId).OnDelete(DeleteBehavior.Cascade);
            e.Property(ge => ge.Payload).HasColumnType("jsonb");
        });

        // Battle reports (H2.2b, SPRINT_H2_2B P1).
        builder.Entity<EncounterRoundStats>(e =>
        {
            e.HasKey(r => new { r.EncounterId, r.RoundNumber });
            e.HasOne(r => r.Encounter).WithMany()
             .HasForeignKey(r => r.EncounterId).OnDelete(DeleteBehavior.Cascade);
            e.Property(r => r.Stats).HasColumnType("jsonb");
        });

        builder.Entity<BattleReport>(e =>
        {
            e.HasKey(r => r.EncounterId);
            e.HasOne(r => r.Encounter).WithOne()
             .HasForeignKey<BattleReport>(r => r.EncounterId).OnDelete(DeleteBehavior.Cascade);
            e.Property(r => r.Totals).HasColumnType("jsonb");
        });
    }

    /// <summary>One ability effect in the profile JSON (3B.3+): damage, heal amount, and an apply_condition's condition copy.</summary>
    private static void ConfigureEffect<TOwner>(OwnedNavigationBuilder<TOwner, AbilityEffectValues> ef) where TOwner : class
    {
        ef.OwnsOne(d => d.Damage, dm => dm.OwnsOne(x => x.BonusIfMoved));
        ef.OwnsOne(d => d.Amount);
        // apply_condition (3B.4): the condition definition, copied into the effect.
        ef.OwnsOne(d => d.Condition, c => c.OwnsOne(x => x.Modifiers, ConfigureModifiers));
    }

    private static void ConfigureModifiers<TOwner>(OwnedNavigationBuilder<TOwner, ModifierValues> m) where TOwner : class
    {
        m.OwnsOne(x => x.DamageTaken);
        m.OwnsOne(x => x.Periodic);
    }
}
