/**
 * The UX variant registry (docs/design/SCENE_LAB.md, "Variants"): each part of the battle screen whose look we're
 * exploring is an **area** with named **variants**. The app draws every area in its default variant; the Scene Lab can
 * pick another (`?variant=elevation:plain`) or show them all side by side (`?compare=elevation`).
 *
 * To explore a new look: add the variant here (id, name, the one-line idea) and implement it where the area is drawn
 * (for elevation, `ELEVATION_STYLES` in `map-viewport/elevation-styles.ts`; `ux-areas.spec.ts` checks the two match).
 * Once one is picked: make it the `defaultVariant`, delete the others here and in code.
 */

/** Which part of the screen an area changes: what the lab's compare mode shows once per variant. */
export type UxSurface = 'map' | 'feed';

export interface UxVariant {
  /** URL id: lowercase, dashes. */
  id: string;
  /** A word or two: "Chevrons", "Contour lines". */
  name: string;
  /** The idea in one line, and its trade-off. */
  description: string;
}

export interface UxArea {
  id: string;
  name: string;
  description: string;
  surface: UxSurface;
  /** What the app ships with. */
  defaultVariant: string;
  /** The default first. */
  variants: readonly UxVariant[];
  /** Scene ids that show this area well: the lab offers them when comparing. */
  scenes: readonly string[];
}

export const UX_AREAS: readonly UxArea[] = [
  {
    id: 'elevation',
    name: 'Elevation',
    description: 'How cell heights, slopes (walkable, +1 uphill) and cliffs (impassable) are drawn on the map.',
    surface: 'map',
    defaultVariant: 'chevrons',
    variants: [
      { id: 'chevrons', name: 'Chevrons', description: 'A lighter wash per level, thick dark cliff lines, two chevrons pointing uphill on each slope edge.' },
      { id: 'plain', name: 'No slope marks', description: 'Shading and cliff lines only: a baseline for what the slope marks add.' },
    ],
    scenes: ['elevation', 'preview-field'],
  },
  {
    id: 'announcement',
    name: 'Exchange card',
    description: 'Where the card announcing each attack (roll, modifiers, outcome) shows over the map during playback.',
    surface: 'map',
    defaultVariant: 'center',
    variants: [
      { id: 'center', name: 'Centre', description: 'In the middle of the map, where the eye is; it can cover the pair the camera centres.' },
      { id: 'upper', name: 'Upper third', description: 'Near the top of the map, clear of the pair in the middle; a longer glance away.' },
    ],
    scenes: ['busy-tick', 'long-march'],
  },
];

export function uxArea(id: string | null | undefined): UxArea | undefined {
  return UX_AREAS.find(a => a.id === id);
}

/** The default variant of every area. */
export function defaultVariants(): Record<string, string> {
  return Object.fromEntries(UX_AREAS.map(a => [a.id, a.defaultVariant]));
}

/**
 * Reads `elevation:plain,feed:grouped` (the lab's `variant` URL parameter): known areas and variants only, the rest
 * ignored.
 */
export function parseVariantParam(param: string | null | undefined): Record<string, string> {
  const chosen: Record<string, string> = {};
  for (const pair of (param ?? '').split(',')) {
    const [areaId, variantId] = pair.split(':');
    const area = uxArea(areaId?.trim());
    if (area?.variants.some(v => v.id === variantId?.trim())) chosen[area.id] = variantId.trim();
  }
  return chosen;
}

/** The `variant` URL parameter for a choice, leaving out defaults; null when everything is default. */
export function formatVariantParam(chosen: Record<string, string>): string | null {
  const pairs = UX_AREAS.filter(a => chosen[a.id] && chosen[a.id] !== a.defaultVariant).map(a => `${a.id}:${chosen[a.id]}`);
  return pairs.length ? pairs.join(',') : null;
}
