import { ComponentFixture, TestBed } from '@angular/core/testing';

import { ClassCardComponent } from './class-card.component';
import { ClassSummaryDto } from '../../../contracts/api-contracts.generated';

describe('ClassCardComponent', () => {
  let component: ClassCardComponent;
  let fixture: ComponentFixture<ClassCardComponent>;
  const ranger: ClassSummaryDto = {
    id: 'ranger', name: 'Ranger', role: 'Archer', description: 'Shoots from afar.', primaryAccuracy: 'ranged',
    profile: {
      id: 'ranger', name: 'Ranger 1', maxHp: 14, maxAp: 5, movementRange: 6, dodge: 12, meleeAccuracy: 0, rangedAccuracy: 3,
      baseDamage: 'd6', abilities: [{ id: 'twin_shot', name: 'Twin Shot', apCost: 3, cooldown: 2, description: 'Two arrows.' }],
    },
    traits: [{ id: 'keen_eyes', name: 'Keen Eyes', description: '+2 vision, +1 perception.' }],
    leyAffinities: [{ id: 'marksman', name: 'Marksman', description: '+1 ranged accuracy per power.' }],
    proficiencies: { weapons: ['bows'], armour: ['light'] },
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ClassCardComponent]
    })
    .compileComponents();

    fixture = TestBed.createComponent(ClassCardComponent);
    component = fixture.componentInstance;
    component.cls = ranger;
    fixture.detectChanges();
  });

  it('shows what the class does at level 1', () => {
    const text = (fixture.nativeElement as HTMLElement).textContent!;
    expect(text).toContain('Ranger');
    expect(text).toContain('14 HP · 5 AP · move 6');
    expect(text).toContain('Twin Shot');
    expect(text).toContain('Keen Eyes: +2 vision, +1 perception.');
    expect(text).toContain('Marksman');
    expect(text).toContain('light, bows');
    const ability = (fixture.nativeElement as HTMLElement).querySelector('.abilities li') as HTMLElement;
    expect(ability.title).toBe('Twin Shot — 3 AP, cooldown 2. Two arrows.');
  });

  it('emits its id when picked', () => {
    let picked = '';
    component.picked.subscribe((id: string) => picked = id);
    (fixture.nativeElement as HTMLElement).querySelector('button')!.click();
    expect(picked).toBe('ranger');
  });
});
