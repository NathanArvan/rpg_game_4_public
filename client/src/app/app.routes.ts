import { Routes } from '@angular/router';
import { LobbyComponent } from './features/lobby/lobby.component';
import { CharacterComponent } from './features/character/character.component';

export const routes: Routes = [
  { path: '', component: LobbyComponent },
  { path: 'character', component: CharacterComponent },
  // Past battles and their reports (H2.2b), loaded when opened.
  { path: 'battles', loadComponent: () => import('./features/battles/battle-list/battle-list.component').then(m => m.BattleListComponent) },
  { path: 'battles/:id', loadComponent: () => import('./features/battles/battle-report/battle-report.component').then(m => m.BattleReportComponent) },
  // The Scene Lab (docs/design/SCENE_LAB.md): its own chunk, so the scenes stay out of the main bundle.
  { path: 'lab', loadComponent: () => import('./features/lab/scene-lab/scene-lab.component').then(m => m.SceneLabComponent) },
  // The old offline sandbox is the Scene Lab's kitchen-sink scene now.
  { path: 'preview', redirectTo: '/lab?scene=preview-field' },
  { path: '**', redirectTo: '' },
];
