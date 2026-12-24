import { HttpErrorResponse } from '@angular/common/http';

/** Why the battle pages couldn't load, in words. */
export function loadProblem(e: HttpErrorResponse): string {
  return e.status === 401 ? 'Log in from the lobby to see your battles.' : "That didn't load. The server may be unreachable.";
}
