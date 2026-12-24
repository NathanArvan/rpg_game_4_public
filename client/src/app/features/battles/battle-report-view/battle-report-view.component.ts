import { DatePipe } from '@angular/common';
import { Component, computed, input, signal } from '@angular/core';
import { BattleCombatant, BattleReport } from '../battle.model';
import {
  SideTotals, SortKey, counts, decimal, endLabel, outcomeLabel, outcomeTone, percent, plural, roundDamage, sideTotals, sortCombatants,
} from '../battle-format';
import { InsightListComponent } from '../insight-list/insight-list.component';
import { CombatantDetailsComponent } from '../combatant-details/combatant-details.component';
import { RoundDamageChartComponent } from '../round-damage-chart/round-damage-chart.component';

/** A battle's report: both sides compared, everyone's numbers, and the damage round by round (H2.2b, SPRINT_H2_2B V3). */
@Component({
  selector: 'app-battle-report-view',
  standalone: true,
  imports: [DatePipe, InsightListComponent, CombatantDetailsComponent, RoundDamageChartComponent],
  templateUrl: './battle-report-view.component.html',
  styleUrl: './battle-report-view.component.scss',
})
export class BattleReportViewComponent {
  readonly report = input.required<BattleReport>();

  readonly columns: readonly { key: SortKey; label: string; title: string }[] = [
    { key: 'dealt', label: 'Dealt', title: 'Damage dealt to enemies' },
    { key: 'taken', label: 'Taken', title: 'Damage taken' },
    { key: 'hit', label: 'Hit %', title: 'Hits out of the attacks they rolled' },
    { key: 'dodge', label: 'Dodge %', title: 'Misses out of the attacks rolled against them' },
    { key: 'd20', label: 'Avg d20', title: 'Average attack d20 (10.5 is average luck)' },
    { key: 'healing', label: 'Healing', title: 'HP they gave back' },
    { key: 'falls', label: 'Falls', title: 'Times they dropped to 0 HP' },
  ];
  /** Null: the battle's own order. */
  readonly sort = signal<{ key: SortKey; descending: boolean } | null>(null);
  readonly openIds = signal<ReadonlySet<string>>(new Set());

  readonly fought = computed(() => this.report().combatants.some(c => c.isMine));
  readonly outcome = computed(() => outcomeLabel(this.report().winningSide, this.fought()));
  readonly tone = computed(() => outcomeTone(this.report().winningSide));
  readonly rounds = computed(() => roundDamage(this.report()));
  readonly withInsights = computed(() => this.report().combatants.filter(c => c.insights.length > 0));
  readonly hasUnseen = computed(() => this.report().combatants.some(c => c.unseen));

  readonly sides = computed(() => (['party', 'enemy'] as const).map(side => {
    const rows = this.report().combatants.filter(c => c.side === side);
    const sort = this.sort();
    return { side, label: side === 'party' ? 'Party' : 'Enemies', rows: sort ? sortCombatants(rows, sort.key, sort.descending) : rows };
  }));

  readonly comparison = computed(() => {
    const party = sideTotals(this.report().combatants, 'party'), enemy = sideTotals(this.report().combatants, 'enemy');
    const row = (label: string, of: (t: SideTotals) => string | number) => ({ label, party: of(party), enemy: of(enemy) });
    return [
      row('Damage dealt', t => t.damageDealt),
      row('Hits', t => t.attacksRolled ? `${percent(t.hits, t.attacksRolled)} (${counts(t.hits, t.attacksRolled)})` : 'No attacks'),
      row('Hits expected', t => t.expectedHits.toFixed(1)),
      row('Attacks wasted', t => t.attacksWasted),
      row('Healing', t => t.healingDone),
      row('Falls', t => t.falls),
    ];
  });

  readonly percent = percent;
  readonly counts = counts;
  readonly decimal = decimal;
  readonly plural = plural;
  readonly endLabel = endLabel;

  /** Highest first, then lowest first, then the battle's order again. */
  sortBy(key: SortKey): void {
    this.sort.update(s => s?.key !== key ? { key, descending: key !== 'name' }
      : s.descending === (key !== 'name') ? { key, descending: !s.descending } : null);
  }

  ariaSort(key: SortKey): 'ascending' | 'descending' | null {
    const s = this.sort();
    return s?.key === key ? (s.descending ? 'descending' : 'ascending') : null;
  }

  arrow(key: SortKey): string {
    const s = this.sort();
    return s?.key === key ? (s.descending ? ' ▾' : ' ▴') : '';
  }

  toggle(c: BattleCombatant): void {
    this.openIds.update(open => {
      const next = new Set(open);
      if (!next.delete(c.id)) next.add(c.id);
      return next;
    });
  }
}
