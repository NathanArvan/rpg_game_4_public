import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { CharacterDto, CreateCharacterRequest, UpdateCharacterRequest } from '../../contracts/api-contracts.generated';

@Injectable({ providedIn: 'root' })
export class CharacterService {
  constructor(private http: HttpClient) {}

  getMyCharacters(): Observable<CharacterDto[]> {
    return this.http.get<CharacterDto[]>('/api/characters/mine');
  }

  createCharacter(req: CreateCharacterRequest): Observable<CharacterDto> {
    return this.http.post<CharacterDto>('/api/characters', req);
  }

  updateCharacter(id: string, req: UpdateCharacterRequest): Observable<CharacterDto> {
    return this.http.put<CharacterDto>(`/api/characters/${id}`, req);
  }

  /** The stopgap rest (SPRINT_H2_1 P6): full HP, no injuries; refused (409) mid-battle. */
  rest(id: string): Observable<CharacterDto> {
    return this.http.post<CharacterDto>(`/api/characters/${id}/rest`, null);
  }

  deleteCharacter(id: string): Observable<void> {
    return this.http.delete<void>(`/api/characters/${id}`);
  }
}
