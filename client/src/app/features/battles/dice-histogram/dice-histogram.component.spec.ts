import { TestBed } from '@angular/core/testing';
import { diceStats } from '../../../testing/builders';
import { DiceHistogramComponent } from './dice-histogram.component';

describe('DiceHistogramComponent', () => {
  it('names a number\'s count when pointed at', () => {
    const fixture = TestBed.createComponent(DiceHistogramComponent);
    fixture.componentRef.setInput('counts', diceStats(20, 20, 3).d20Counts);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    el.querySelectorAll('.hit')[19].dispatchEvent(new Event('mouseenter'));
    fixture.detectChanges();
    expect(el.querySelector('.readout')!.textContent).toBe('20 came up 2×');
  });
});
