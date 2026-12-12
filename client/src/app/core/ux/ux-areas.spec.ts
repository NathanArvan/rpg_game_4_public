import { UX_AREAS, formatVariantParam, parseVariantParam } from './ux-areas';
import { ELEVATION_STYLES } from '../../features/encounter/map-viewport/elevation-styles';
import { SCENES } from '../../features/lab/scenes';

describe('UX areas', () => {
  it('have unique, URL-safe ids, a default that exists listed first, and scenes that exist', () => {
    const ids = UX_AREAS.map(a => a.id);
    expect(new Set(ids).size).toBe(ids.length);
    for (const area of UX_AREAS) {
      expect(area.id).toMatch(/^[a-z0-9-]+$/);
      expect(area.variants[0].id).withContext(area.id).toBe(area.defaultVariant);
      const variantIds = area.variants.map(v => v.id);
      expect(new Set(variantIds).size).withContext(area.id).toBe(variantIds.length);
      for (const v of variantIds) expect(v).toMatch(/^[a-z0-9-]+$/);
      for (const s of area.scenes) expect(SCENES.some(x => x.id === s)).withContext(`${area.id}: ${s}`).toBeTrue();
    }
  });

  it('elevation variants match the drawn styles', () => {
    const area = UX_AREAS.find(a => a.id === 'elevation')!;
    expect(area.variants.map(v => v.id).sort()).toEqual(Object.keys(ELEVATION_STYLES).sort());
  });

  it('parses and formats the variant URL parameter', () => {
    expect(parseVariantParam('elevation:plain,bogus:x,elevation2:y')).toEqual({ elevation: 'plain' });
    expect(parseVariantParam(null)).toEqual({});
    expect(formatVariantParam({ elevation: 'plain' })).toBe('elevation:plain');
    expect(formatVariantParam({ elevation: 'chevrons' })).toBeNull();
  });
});
