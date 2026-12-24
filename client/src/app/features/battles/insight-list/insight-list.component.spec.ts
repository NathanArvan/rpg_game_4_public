import { TestBed } from '@angular/core/testing';
import { InsightListComponent } from './insight-list.component';

describe('InsightListComponent', () => {
  it('marks each line with an icon and a name for it, not only a colour', () => {
    const fixture = TestBed.createComponent(InsightListComponent);
    fixture.componentRef.setInput('insights', [
      { rule: 'decisive_modifier', tone: 'good', text: 'A' }, { rule: 'unspent_ap', tone: 'bad', text: 'B' }, { rule: 'luck', tone: 'neutral', text: 'C' },
    ]);
    fixture.detectChanges();
    const marks = [...(fixture.nativeElement as HTMLElement).querySelectorAll('.mark')];
    expect(marks.map(m => m.textContent)).toEqual(['✓', '!', '•']);
    expect(marks.map(m => m.getAttribute('aria-label'))).toEqual(['Went well', 'To look at', 'Worth knowing']);
  });
});
