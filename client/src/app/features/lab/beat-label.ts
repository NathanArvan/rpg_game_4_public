import { ExchangeStep, PlaybackBeat, PlaybackPhase } from '../../core/services/playback-timeline';

const PHASE_NAMES: Record<PlaybackPhase, string> = {
  frame: 'Framing', paths: 'Paths', movement: 'Movement', reaction: 'Reaction', attacks: 'Attacks', defeats: 'Defeats', revives: 'Revives', effects: 'Effects', spotted: 'Spotted',
  periodic: 'Periodic', bleedout: 'Bleedout', expiries: 'Expiries', unused: 'Unused reactions', idle: 'Idle',
};

const STEP_NAMES: Record<ExchangeStep, string> = { lead: 'spotlight', announce: 'card', impact: 'lands', log: 'log' };

/** End-of-round beats belong to no tick of their own. */
const END_OF_ROUND: ReadonlySet<PlaybackPhase> = new Set(['periodic', 'bleedout', 'expiries', 'unused']);

export interface BeatLabel {
  /** "Tick 1 · Movement" or "End of round · Bleedout". */
  heading: string;
  /** What the beat shows, from its feed lines, else its floating text, else empty. */
  detail: string;
}

/**
 * Words for one playback beat, for the Scene Lab's beat list. Feed lines win (they say what happened); section headings
 * ("— Round 3 Resolution —", "Tick 2") are left out.
 */
export function describeBeat(beat: PlaybackBeat): BeatLabel {
  const isEndOfRound = END_OF_ROUND.has(beat.phase);
  const step = beat.step ? ` (${STEP_NAMES[beat.step]})` : '';
  const heading = `${isEndOfRound ? 'End of round' : `Tick ${beat.tick + 1}`} · ${PHASE_NAMES[beat.phase] ?? beat.phase}${step}`;
  const lines = (beat.feed ?? []).filter(l => !/^— .* —$/.test(l) && !/^Tick \d+$/.test(l));
  if (lines.length > 0) return { heading, detail: lines.join(' · ') };
  if (beat.announce) return { heading, detail: `${beat.announce.title}: ${beat.announce.outcome}` };
  const floats = (beat.floats ?? []).map(f => f.text);
  return { heading, detail: floats.join(' ') };
}
