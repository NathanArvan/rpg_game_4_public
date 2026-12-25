import { Injectable } from '@angular/core';
import { CreateCharacterRequest } from '../../contracts/api-contracts.generated';

@Injectable({ providedIn: 'root' })
export class DevService {
  private adjectives = ['swift', 'bold', 'dark', 'iron', 'silver', 'storm', 'frost', 'ember', 'stone', 'wild'];
  private nouns = ['oak', 'wolf', 'hawk', 'river', 'blade', 'forge', 'ash', 'thorn', 'crest', 'vale'];
  private fantasyNames = ['Theron', 'Lyria', 'Corvin', 'Seraphel', 'Daxon', 'Mira', 'Aldric', 'Zara', 'Fenwick', 'Isolde'];

  private pick<T>(arr: T[]): T {
    return arr[Math.floor(Math.random() * arr.length)];
  }

  private roll(min: number, max: number): number {
    return Math.floor(Math.random() * (max - min + 1)) + min;
  }

  randomUser(): { username: string; displayName: string; password: string } {
    // Long enough that a dev database full of E2E users doesn't make sign-ups hit a taken name.
    const suffix = String(this.roll(10_000_000, 99_999_999));
    return {
      username: this.pick(this.adjectives) + this.pick(this.nouns) + suffix,
      displayName: this.pick(this.fantasyNames),
      password: 'TestPass123!',
    };
  }

  /** A random name and one of the classes (H2.1: characters are created by class, SPRINT_H2_1 P3). */
  randomCharacter(classIds: string[]): CreateCharacterRequest {
    const surname = this.pick(this.nouns);
    return {
      name: this.pick(this.fantasyNames) + ' ' + surname.charAt(0).toUpperCase() + surname.slice(1),
      classId: this.pick(classIds),
    };
  }
}
