import { CommonModule } from '@angular/common';
import { Component, OnInit, isDevMode } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import { Store } from '@ngxs/store';
import { Observable } from 'rxjs';
import { CharacterService } from '../../core/services/character.service';
import { ClassCatalogService } from '../../core/services/class-catalog.service';
import { ClassSummaryDto } from '../../contracts/api-contracts.generated';
import { DevService } from '../../core/services/dev.service';
import { LoadMyCharacters, SelectCharacter, SetMyCharacter } from '../../state/character/character.actions';
import { CharacterSummary } from '../../state/character/character.model';
import { CharacterState } from '../../state/character/character.state';
import { ClassCardComponent } from './class-card/class-card.component';
import {
  abilityTooltip, characterTitle, hpLabel, hpPercent, injuryLabel, needsRest, profileNumbers, traitLine,
} from './character-format';

/**
 * The character screen (H2.1, SPRINT_H2_1 P3): characters are created by class (a class picker of cards), listed with
 * their HP, injuries and whether they're in a battle, rested with the stopgap Rest (P6), renamed and deleted.
 */
@Component({
  selector: 'app-character',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, ClassCardComponent],
  templateUrl: './character.component.html',
  styleUrl: './character.component.css',
})
export class CharacterComponent implements OnInit {
  characters$: Observable<CharacterSummary[]>;
  selected$: Observable<CharacterSummary | null>;
  loading$: Observable<boolean>;
  classes: ClassSummaryDto[] = [];

  showCreate = false;
  formError = '';
  /** The create form: a name and a class. */
  newName = '';
  newClassId = '';
  /** The edit form: renaming only (the class never changes, Q8). */
  editName = '';

  readonly devBuild = isDevMode();
  readonly title = characterTitle;
  readonly hpLabel = hpLabel;
  readonly hpPercent = hpPercent;
  readonly injuryLabel = injuryLabel;
  readonly needsRest = needsRest;
  readonly numbers = profileNumbers;
  readonly abilityTooltip = abilityTooltip;
  readonly traitLine = traitLine;

  constructor(
    private store: Store,
    private characterService: CharacterService,
    private dev: DevService,
    classCatalog: ClassCatalogService,
  ) {
    classCatalog.getClasses().subscribe({
      next: classes => this.classes = classes,
      error: e => console.error('[character] failed to load classes:', e),
    });
    this.characters$ = store.select(CharacterState.characters);
    this.selected$ = store.select(CharacterState.selected);
    this.loading$ = store.select(CharacterState.loading);
  }

  ngOnInit(): void {
    this.store.dispatch(new LoadMyCharacters());
  }

  get canCreate(): boolean {
    return this.newName.trim().length > 0 && this.newClassId !== '';
  }

  selectCharacter(c: CharacterSummary): void {
    this.editName = c.name ?? '';
    this.formError = '';
    this.store.dispatch(new SelectCharacter(c));
  }

  back(): void {
    this.formError = '';
    this.store.dispatch(new SelectCharacter(null));
  }

  openCreate(): void {
    this.showCreate = true;
    this.formError = '';
  }

  cancelCreate(): void {
    this.showCreate = false;
    this.newName = '';
    this.newClassId = '';
    this.formError = '';
  }

  quickCreateCharacter(): void {
    this.formError = '';
    const classIds = this.classes.map(c => c.id!).filter(Boolean);
    if (classIds.length === 0) {
      this.formError = 'Quick create failed: the classes haven\'t loaded.';
      return;
    }
    this.characterService.createCharacter(this.dev.randomCharacter(classIds)).subscribe({
      next: () => this.store.dispatch(new LoadMyCharacters()),
      error: (e) => { this.formError = 'Quick create failed: ' + errorText(e); },
    });
  }

  createCharacter(): void {
    if (!this.canCreate) return;
    this.formError = '';
    this.characterService.createCharacter({ name: this.newName.trim(), classId: this.newClassId }).subscribe({
      next: () => {
        this.store.dispatch(new LoadMyCharacters());
        this.cancelCreate();
      },
      error: (e) => { this.formError = 'Failed to create: ' + errorText(e); },
    });
  }

  saveCharacter(id: string | undefined): void {
    if (!id || !this.editName.trim()) return;
    this.formError = '';
    this.characterService.updateCharacter(id, { name: this.editName.trim() }).subscribe({
      next: (c) => this.store.dispatch(new SetMyCharacter(c)),
      error: (e) => { this.formError = 'Failed to save: ' + errorText(e); },
    });
  }

  /** The stopgap rest (SPRINT_H2_1 P6): full HP, no injuries. */
  rest(c: CharacterSummary, event?: Event): void {
    event?.stopPropagation();
    if (!c.id) return;
    this.formError = '';
    this.characterService.rest(c.id).subscribe({
      next: (rested) => {
        const selected = this.store.selectSnapshot(CharacterState.selected);
        this.store.dispatch(new SetMyCharacter(rested));
        if (selected?.id !== rested.id) this.store.dispatch(new SelectCharacter(selected));
      },
      error: (e) => { this.formError = 'Failed to rest: ' + errorText(e); },
    });
  }

  deleteCharacter(id: string | undefined): void {
    if (!id) return;
    this.characterService.deleteCharacter(id).subscribe({
      next: () => {
        this.store.dispatch(new SelectCharacter(null));
        this.store.dispatch(new LoadMyCharacters());
      },
      error: (e) => { this.formError = 'Failed to delete: ' + errorText(e); },
    });
  }
}

/** The server's reason (a ProblemDetails' detail or a validation message) when there is one. */
function errorText(e: any): string {
  const body = e?.error;
  if (body?.detail) return body.detail;
  const firstValidation = body?.errors && Object.values(body.errors as Record<string, string[]>)[0]?.[0];
  return firstValidation ?? e?.message ?? 'Unknown error';
}
