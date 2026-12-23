import { Injectable } from '@angular/core';
import { Action, Selector, State, StateContext } from '@ngxs/store';
import { AddFeedBatch, AddFeedEntry, ClearFeed, MarkFeedRead } from './feed.actions';
import { FeedEntry, FeedStateModel } from './feed.model';
import { RestoreEncounter } from '../encounter/encounter.actions';

/** The feed line a rejoin adds (SPRINT_H2_1 R6): there's no history, just where the battle picks up. */
export function rejoinedLine(round: number): string {
  return `— Rejoined (round ${round}) —`;
}

@State<FeedStateModel>({
  name: 'feed',
  defaults: {
    entries: [],
    unreadCount: 0,
  },
})
@Injectable()
export class FeedState {
  @Selector()
  static entries(state: FeedStateModel): FeedEntry[] {
    return state.entries;
  }

  @Selector()
  static unreadCount(state: FeedStateModel): number {
    return state.unreadCount;
  }

  @Action(AddFeedEntry)
  addEntry(ctx: StateContext<FeedStateModel>, { text }: AddFeedEntry) {
    const entry: FeedEntry = { id: crypto.randomUUID(), text, timestamp: new Date() };
    const state = ctx.getState();
    ctx.patchState({
      entries: [...state.entries, entry],
      unreadCount: state.unreadCount + 1,
    });
  }

  @Action(AddFeedBatch)
  addBatch(ctx: StateContext<FeedStateModel>, { texts }: AddFeedBatch) {
    const now = new Date();
    // Oldest first: new lines go at the bottom, in the order given.
    const newEntries: FeedEntry[] = texts.map(text => ({
      id: crypto.randomUUID(),
      text,
      timestamp: now,
    }));
    const state = ctx.getState();
    ctx.patchState({
      entries: [...state.entries, ...newEntries],
      unreadCount: state.unreadCount + newEntries.length,
    });
  }

  @Action(MarkFeedRead)
  markRead(ctx: StateContext<FeedStateModel>) {
    ctx.patchState({ unreadCount: 0 });
  }

  @Action(RestoreEncounter)
  restoreEncounter(ctx: StateContext<FeedStateModel>, { result }: RestoreEncounter) {
    if (!result.encounter) return;
    this.addBatch(ctx, new AddFeedBatch([rejoinedLine(result.encounter.planning.roundNumber)]));
  }

  @Action(ClearFeed)
  clearFeed(ctx: StateContext<FeedStateModel>) {
    ctx.patchState({ entries: [], unreadCount: 0 });
  }
}
