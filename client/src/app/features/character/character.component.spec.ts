import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideStore, Store } from '@ngxs/store';
import { of, throwError } from 'rxjs';
import { CharacterComponent } from './character.component';
import { CharacterService } from '../../core/services/character.service';
import { ClassCatalogService } from '../../core/services/class-catalog.service';
import { CharacterState } from '../../state/character/character.state';
import { CharacterSummary } from '../../state/character/character.model';
import { ClassSummaryDto } from '../../contracts/api-contracts.generated';

describe('CharacterComponent', () => {
  let fixture: ComponentFixture<CharacterComponent>;
  let component: CharacterComponent;
  let store: Store;
  let characters: jasmine.SpyObj<CharacterService>;
  let mine: CharacterSummary[];

  const classes: ClassSummaryDto[] = [
    { id: 'vanguard', name: 'Vanguard', role: 'Protector', description: 'Holds the line.', profile: { maxHp: 24, abilities: [] } },
    { id: 'ranger', name: 'Ranger', role: 'Archer', description: 'Shoots.', profile: { maxHp: 14, abilities: [] } },
  ];
  const mira = (overrides: Partial<CharacterSummary> = {}): CharacterSummary => ({
    id: 'mira', name: 'Mira', classId: 'ranger', className: 'Ranger', level: 1, xp: 0, choices: {},
    injuries: 2, maxHp: 12, uninjuredMaxHp: 14, currentHp: 6, traits: [], activeEncounterId: null,
    profile: { maxHp: 12, abilities: [] }, ...overrides,
  });

  const element = () => fixture.nativeElement as HTMLElement;

  beforeEach(async () => {
    mine = [mira()];
    characters = jasmine.createSpyObj<CharacterService>('CharacterService',
      ['getMyCharacters', 'createCharacter', 'updateCharacter', 'rest', 'deleteCharacter']);
    characters.getMyCharacters.and.callFake(() => of(mine));
    await TestBed.configureTestingModule({
      imports: [CharacterComponent],
      providers: [
        provideStore([CharacterState]),
        provideRouter([]),
        { provide: CharacterService, useValue: characters },
        { provide: ClassCatalogService, useValue: { getClasses: () => of(classes) } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(CharacterComponent);
    component = fixture.componentInstance;
    store = TestBed.inject(Store);
    fixture.detectChanges();
  });

  it('lists characters by class and level, with their HP and injuries', () => {
    const card = element().querySelector('.character-card')!;
    expect(card.textContent).toContain('Mira — Ranger 1');
    expect(card.textContent).toContain('6 / 12');
    expect(card.textContent).toContain('🩹 2 (−2 max HP)');
    expect(card.textContent).not.toContain('In a battle');
  });

  it('creates a character from a name and a picked class card', () => {
    characters.createCharacter.and.returnValue(of(mira({ id: 'bram', name: 'Bram' })));
    component.openCreate();
    fixture.detectChanges();
    expect(element().querySelectorAll('app-class-card').length).toBe(2);
    expect(component.canCreate).toBeFalse();

    component.newName = ' Bram ';
    (element().querySelector('[data-class="vanguard"]') as HTMLElement).click();
    expect(component.canCreate).toBeTrue();
    component.createCharacter();

    expect(characters.createCharacter).toHaveBeenCalledWith({ name: 'Bram', classId: 'vanguard' });
    expect(component.showCreate).toBeFalse();
  });

  it('rests a character from the list without opening it', () => {
    characters.rest.and.returnValue(of(mira({ currentHp: 14, maxHp: 14, injuries: 0 })));
    (element().querySelector('.rest-btn') as HTMLElement).click();
    expect(characters.rest).toHaveBeenCalledWith('mira');
    expect(store.selectSnapshot(CharacterState.selected)).toBeNull();
    expect(store.selectSnapshot(CharacterState.characters)[0].currentHp).toBe(14);
  });

  it('says when a character is in a battle, and greys out Rest', async () => {
    mine = [mira({ activeEncounterId: 'e1' })];
    component.ngOnInit();
    fixture.detectChanges();
    expect(element().querySelector('.character-card')!.textContent).toContain('In a battle');
    expect((element().querySelector('.rest-btn') as HTMLButtonElement).disabled).toBeTrue();
  });

  it('shows the server\'s reason when a rest is refused', () => {
    characters.rest.and.returnValue(throwError(() => ({ error: { detail: 'Mira can\'t rest during a battle.' } })));
    component.rest(mira());
    expect(component.formError).toBe('Failed to rest: Mira can\'t rest during a battle.');
  });
});
