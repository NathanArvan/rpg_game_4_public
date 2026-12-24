import { TestBed } from '@angular/core/testing';
import { RoundDamageChartComponent } from './round-damage-chart.component';

describe('RoundDamageChartComponent', () => {
  const show = () => {
    const fixture = TestBed.createComponent(RoundDamageChartComponent);
    fixture.componentRef.setInput('rounds', [
      { round: 1, party: 0, enemy: 4, partyFell: [], enemyFell: [] },
      { round: 2, party: 8, enemy: 2, partyFell: ['Bram'], enemyFell: ['Goblin'] },
    ]);
    fixture.detectChanges();
    return fixture;
  };

  it('draws a bar per side that dealt damage and marks who fell', () => {
    const el: HTMLElement = show().nativeElement;
    const paths = (round: number, selector: string) => el.querySelectorAll(`[data-round="${round}"] path${selector}`).length;
    expect([paths(1, '.party:not(.fell)'), paths(1, '.enemy:not(.fell)'), paths(1, '.fell')]).toEqual([0, 1, 0]);
    expect([paths(2, ':not(.fell)'), paths(2, '.fell')]).toEqual([2, 2]);
    expect(el.querySelector('[data-round="2"]')!.getAttribute('aria-label')).toBe('Round 2: party 8 damage, enemies 2 damage. Fell: Bram, Goblin.');
  });

  it('reads out the round with focus, and has every number in the table', () => {
    const fixture = show();
    const el: HTMLElement = fixture.nativeElement;
    el.querySelector('[data-round="2"]')!.dispatchEvent(new Event('focus'));
    fixture.detectChanges();
    expect(el.querySelector('.readout')!.textContent!.replace(/\s+/g, ' ')).toContain('fell: Bram, Goblin');
    expect([...el.querySelectorAll('tbody tr:last-child td')].map(td => td.textContent)).toEqual(['2', '8', '2', 'Bram, Goblin']);
  });
});
