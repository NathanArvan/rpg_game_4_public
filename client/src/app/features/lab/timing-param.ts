import { PLAYBACK_TIMING, PlaybackTiming } from '../../core/services/playback-timeline';

/**
 * The Scene Lab's `?timing=` parameter: other pause and animation lengths to try, as `name:ms` pairs, e.g.
 * `?timing=framePauseMs:800,pathPreviewMs:1000`. Names are `PlaybackTiming`'s; unknown names and values that aren't
 * whole milliseconds (0–10000) are ignored.
 */
export function parseTimingParam(param: string | null): Partial<PlaybackTiming> {
  const timing: Partial<PlaybackTiming> = {};
  for (const pair of (param ?? '').split(',')) {
    const [name, value] = pair.split(':').map(s => s.trim());
    if (!name || !(name in PLAYBACK_TIMING) || !/^\d+$/.test(value ?? '')) continue;
    const ms = Number(value);
    if (ms <= 10000) timing[name as keyof PlaybackTiming] = ms;
  }
  return timing;
}

