import { Component, computed, input } from '@angular/core';
import { BattleCombatant } from '../battle.model';
import { counts, decimal, percent, plural, swingLines, wastedCount, wastedLabel } from '../battle-format';
import { DiceHistogramComponent } from '../dice-histogram/dice-histogram.component';

interface Group {
  title: string;
  lines: { label: string; value: string }[];
}

/** Everything one combatant did, opened from their row in the report (H2.2b, SPRINT_H2_2B V3). Lines at zero are left out. */
@Component({
  selector: 'app-combatant-details',
  standalone: true,
  imports: [DiceHistogramComponent],
  templateUrl: './combatant-details.component.html',
  styleUrl: './combatant-details.component.scss',
})
export class CombatantDetailsComponent {
  readonly combatant = input.required<BattleCombatant>();
  readonly stats = computed(() => this.combatant().stats);
  readonly swings = computed(() => swingLines(this.stats().swings));
  readonly percent = percent;
  readonly counts = counts;
  readonly decimal = decimal;

  readonly groups = computed<Group[]>(() => {
    const s = this.stats();
    const some = (label: string, n: number, value = `${n}`) => n > 0 ? [{ label, value }] : [];
    return [
      {
        title: 'Attacking', lines: [
          ...some('Hits', s.attacksRolled, `${s.hits} of ${s.attacksRolled} (${s.expectedHits.toFixed(1)} expected)`),
          ...some('Attacks wasted', wastedCount(s), wastedLabel(s)),
          ...some('Biggest hit', s.biggestHit),
          ...some('Damage over time', s.periodicDamage),
          ...some('Damage past 0 HP', s.overkill),
          ...some('Dropped', s.fallsCaused, plural(s.fallsCaused, 'enemy', 'enemies')),
          ...some('Finishing blows', s.finishingBlows),
          ...some('Damage to allies', s.damageToAllies),
        ],
      },
      {
        title: 'Defending', lines: [
          ...some('Attacks dodged', s.attacksAgainst,
            `${s.missesAgainst} of ${s.attacksAgainst} (${(s.attacksAgainst - s.expectedHitsAgainst).toFixed(1)} expected)`),
          ...some('Attacks intercepted', s.attacksIntercepted, `${s.attacksIntercepted} (${s.damageIntercepted} damage)`),
          ...some('Fell', s.falls, plural(s.falls, 'time')),
          ...some('Healing received', s.healingReceived),
        ],
      },
      {
        title: 'Support', lines: [
          ...some('Healing', s.healingDone),
          ...some('Healing over max HP', s.overheal),
          ...some('Got back up', s.revives, plural(s.revives, 'ally', 'allies')),
          ...some('Stabilized', s.stabilizes),
          ...some('Conditions applied', s.conditionsApplied),
          ...some('Conditions resisted', s.conditionsResisted),
        ],
      },
      {
        title: 'Actions and movement', lines: [
          ...some('AP spent', s.apAvailable, `${s.apSpent} of ${s.apAvailable} (${percent(s.apSpent, s.apAvailable)})`),
          ...some('AP on actions that did nothing', s.apWasted),
          ...some('Actions blocked', s.actionsBlocked),
          ...some('Cells moved', s.cellsMoved),
          ...some('Rounds standing', s.roundsStanding),
        ],
      },
      {
        title: 'Reactions', lines: [
          ...some('Opportunity attacks made', s.opportunityAttacksMade, `${s.opportunityAttacksMade} (${s.opportunityDamageDealt} damage)`),
          ...some('Opportunity attacks provoked', s.opportunityAttacksProvoked, `${s.opportunityAttacksProvoked} (${s.opportunityDamageTaken} damage)`),
          ...some('Prepared reactions', s.reactionsPrepared, `${s.reactionsFired} of ${s.reactionsPrepared} fired`),
        ],
      },
    ].filter(g => g.lines.length > 0);
  });
}
