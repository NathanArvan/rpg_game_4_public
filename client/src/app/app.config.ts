import { ApplicationConfig, inject, isDevMode, provideAppInitializer, provideZoneChangeDetection } from '@angular/core';
import { provideRouter } from '@angular/router';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { authInterceptor } from './core/interceptors/auth.interceptor';
import { provideStore } from '@ngxs/store';
import { withNgxsReduxDevtoolsPlugin } from '@ngxs/devtools-plugin';
import { withNgxsLoggerPlugin } from '@ngxs/logger-plugin';
import { routes } from './app.routes';
import { SessionState } from './state/session/session.state';
import { CharacterState } from './state/character/character.state';
import { EncounterState } from './state/encounter/encounter.state';
import { MapState } from './state/map/map.state';
import { FeedState } from './state/feed/feed.state';
import { RoundCaptureService } from './core/ux/round-capture.service';
import { AuthService } from './core/services/auth.service';
import { GameHubService } from './core/services/game-hub.service';

export const appConfig: ApplicationConfig = {
  providers: [
    provideZoneChangeDetection({ eventCoalescing: true }),
    provideRouter(routes),
    provideHttpClient(withInterceptors([authInterceptor])),
    provideStore([SessionState, CharacterState, EncounterState, MapState, FeedState], withNgxsReduxDevtoolsPlugin(), withNgxsLoggerPlugin({ disabled: true })),
    // 📋 Copy round (dev builds): start listening before the first encounter starts (docs/design/SCENE_LAB.md).
    provideAppInitializer(() => { if (isDevMode()) inject(RoundCaptureService); }),
    // A reload mid-battle goes back into it (SPRINT_H2_1 R7). Not awaited: the app starts while the hub connects.
    provideAppInitializer(() => {
      if (inject(AuthService).isLoggedIn()) void inject(GameHubService).restoreSession();
    }),
  ],
};
