import { ComponentFixture, TestBed } from '@angular/core/testing';

import { AbilityBarComponent } from './ability-bar.component';
import { AbilityDto } from '../../../contracts/hub-contracts.generated';
import { Combatant } from '../../../state/encounter/encounter.model';
import { entry } from '../../../state/encounter/plan-queue';
import { makeAbility, makeAbilityCondition, makeCombatant, makeLeyAffinity, makeLeyPoint, makePreparedAbility } from '../../../testing/builders';

describe('AbilityBarComponent', () => {
  let component: AbilityBarComponent;
  let fixture: ComponentFixture<AbilityBarComponent>;

  const powerStrike: AbilityDto = makeAbility({
    id: 'power_strike', name: 'Power Strike', description: 'A heavy blow.', apCost: 3, cooldown: 2, tags: ['melee'],
  });
  const firebolt: AbilityDto = makeAbility({
    id: 'firebolt', name: 'Firebolt', description: 'A heavy blow.', apCost: 3, cooldown: 1, tags: ['melee'], targeting: { range: 8 },
  });
  const hero = (cooldowns: Record<string, number> = {}): Combatant =>
    makeCombatant({ id: 'h', characterName: 'Hero', abilities: [powerStrike, firebolt], cooldowns });

  const allButtons = () => Array.from(fixture.nativeElement.querySelectorAll('.ability-btn')) as HTMLButtonElement[];
  /** The abilities' buttons, after the two basic attacks. */
  const buttons = () => allButtons().slice(2);

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AbilityBarComponent]
    })
    .compileComponents();

    fixture = TestBed.createComponent(AbilityBarComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('disables an ability that requires Channeling off a ley point, and previews Channeling on one (3M.5)', () => {
    const burst = makeAbility({ id: 'ley_burst', name: 'Ley Burst', apCost: 2, cooldown: 3, requiresChanneling: true, targeting: { kind: 'auto' } });
    component.combatant = makeCombatant({ id: 'm', abilities: [burst, powerStrike], leyAffinities: [makeLeyAffinity()] });
    component.leyKnown = true;
    component.leyCell = null;
    fixture.detectChanges();
    const [burstButton] = buttons();
    expect(burstButton.disabled).toBeTrue();
    expect(burstButton.title).toContain('Needs you on a ley point');
    expect(burstButton.title).toContain('Only works on a ley point');

    component.leyCell = { power: 3, aspects: [], points: [makeLeyPoint()] };
    fixture.detectChanges();
    const [burstOn, strikeOn] = buttons();
    expect(burstOn.disabled).toBeFalse();
    expect(strikeOn.title).toContain('⚡ Channeling Heart: +3 melee damage');
  });

  it("explains Hide and warns when an enemy would see the hider (3C PR 4)", () => {
    const hide = makeAbility({ id: 'hide', name: 'Hide', apCost: 1, cooldown: 2, tags: ['stealth'], targeting: { kind: 'self' } });
    component.combatant = makeCombatant({ id: 'k', abilities: [hide, powerStrike] });
    fixture.detectChanges();
    const [hideButton, strikeButton] = buttons();
    expect(hideButton.title).toContain("Enemies can't see or target it");
    expect(hideButton.title).not.toContain('Hide will fail');
    expect(strikeButton.title).not.toContain("Enemies can't see");

    component.hideWatchers = ['Goblin'];
    fixture.detectChanges();
    expect(buttons()[0].title).toContain('⚠ Goblin can see you there — Hide will fail');
  });

  it('shows nothing without a combatant', () => {
    expect(allButtons().length).toBe(0);
  });

  it('offers the basic attacks first, to everyone, as buttons like the abilities', () => {
    component.combatant = makeCombatant({ id: 'h', abilities: [], apCosts: { ranged_attack: 1 } });
    const toggled: string[] = [];
    component.toggle.subscribe((id: string) => toggled.push(id));
    fixture.detectChanges();

    const [melee, ranged] = allButtons();
    expect(melee.textContent).toMatch(/⚔\s*Melee Attack\s*2 AP/);
    expect(ranged.textContent).toMatch(/🏹\s*Ranged Attack\s*1 AP/); // its own AP cost
    expect(melee.title).toContain('Target: an enemy adjacent');
    expect(ranged.title).toContain('Target: an enemy anywhere in sight');
    melee.click();
    ranged.click();
    expect(toggled).toEqual(['melee_attack', 'ranged_attack']);
  });

  it('ends with Stabilize for party characters, disabled until an ally is down', () => {
    component.combatant = makeCombatant({ id: 'h', combatantType: 'player', abilities: [powerStrike], apCosts: { stabilize: 1 } });
    fixture.detectChanges();
    const button = allButtons()[3];
    expect(button.textContent).toMatch(/✚\s*Stabilize\s*1 AP/); // Field Medic's cost
    expect(button.disabled).toBeTrue();
    expect(button.title).toContain('No ally is down');

    component.allyDown = true;
    fixture.detectChanges();
    expect(button.disabled).toBeFalse();
    expect(button.title).toContain('Target: a downed ally adjacent');

    component.combatant = makeCombatant({ id: 'm', combatantType: 'monster', abilities: [] });
    fixture.detectChanges();
    expect(allButtons().length).toBe(2);
  });

  it('allows a basic attack again after one is queued, until AP runs out', () => {
    component.combatant = makeCombatant({ id: 'h', maxAp: 4 });
    component.queue = [entry('melee_attack', { targetCombatantId: 'g' })];
    fixture.detectChanges();
    expect(allButtons()[0].disabled).toBeFalse();

    component.queue = [...component.queue, entry('melee_attack', { targetCombatantId: 'g' })];
    fixture.detectChanges();
    expect(allButtons()[0].disabled).toBeTrue();
    expect(allButtons()[0].title).toContain('Not enough AP left');
  });

  it('shows one button per ability, with its AP cost and any cooldown', () => {
    component.combatant = hero({ firebolt: 1 });
    fixture.detectChanges();

    const [strike, bolt] = buttons();
    expect(strike.textContent).toContain('Power Strike');
    expect(strike.textContent).toContain('3 AP');
    expect(strike.disabled).toBeFalse();
    expect(bolt.textContent).toContain('⏳ 1');
    expect(bolt.disabled).toBeTrue();
    expect(bolt.title).toContain('On cooldown for 1 more round');
  });

  it('disables an ability once queued or unaffordable', () => {
    component.combatant = hero();
    component.queue = [entry('ability', { abilityId: 'power_strike', targetCombatantId: 'g' })];
    fixture.detectChanges();

    const [strike, bolt] = buttons();
    expect(strike.title).toContain('Already queued this round');
    expect(bolt.title).toContain('Not enough AP left'); // 3 + 3 > 4
    expect(strike.disabled && bolt.disabled).toBeTrue();
  });

  it('emits the ability to arm, and marks the armed one', () => {
    component.combatant = hero();
    const toggled: string[] = [];
    component.toggle.subscribe((id: string) => toggled.push(id));
    fixture.detectChanges();

    buttons()[0].click();
    expect(toggled).toEqual(['power_strike']);

    component.armedAbilityId = 'power_strike';
    fixture.detectChanges();
    expect(buttons()[0].classList).toContain('armed');
  });

  it('describes the ability in its tooltip', () => {
    expect(AbilityBarComponent.tooltip(firebolt, null))
      .toBe('Firebolt — 3 AP · cooldown 1 round\nA heavy blow.\nTarget: an enemy within 8 cells');
  });

  it('says which conditions an ability applies, in words (3B.4)', () => {
    const mark = makeAbility({
      id: 'mark', name: 'Mark', apCost: 1, cooldown: 2, targeting: { range: 8 },
      appliesConditions: [makeAbilityCondition({ duration: 1 })],
    });
    expect(AbilityBarComponent.tooltip(mark, null)).toContain('Applies marked (takes 2 extra damage per hit) until end of next round');
    const strike = makeAbility({ appliesConditions: [makeAbilityCondition({ duration: 0, requiresHit: true, condition: { id: 'dazzled', name: 'Dazzled', modifiers: { accuracy: -3, attackKind: 'ranged' } } })] });
    expect(AbilityBarComponent.tooltip(strike, null)).toContain('Applies Dazzled (-3 to hit (ranged)) until end of round, on a hit');
  });

  it('marks a prepared reaction with 👁 and its trigger, and greys out the rest once it ends the queue (3B.6)', () => {
    const brace = makePreparedAbility({ description: 'Strike whoever steps in.' });
    component.combatant = makeCombatant({ id: 'h', characterName: 'Hero', abilities: [powerStrike, brace], maxAp: 6 });
    fixture.detectChanges();
    const [strike, watch] = buttons();
    expect(watch.classList).toContain('prepared');
    expect(watch.textContent).toContain('👁');
    expect(watch.title).toContain('👁 Reacts when an enemy steps into reach, until the end of the round. Ends your queue.');

    component.queue = [entry('ability', { abilityId: 'brace' })];
    fixture.detectChanges();
    expect(strike.disabled).toBeTrue();
    expect(strike.title).toContain('(A prepared reaction ends the queue)');
  });
});
