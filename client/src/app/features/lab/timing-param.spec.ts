import { parseTimingParam } from './timing-param';

describe('Scene Lab ?timing= parameter', () => {
  it('reads name:ms pairs and ignores what it does not know', () => {
    expect(parseTimingParam('framePauseMs:800, pathPreviewMs:1000')).toEqual({ framePauseMs: 800, pathPreviewMs: 1000 });
    expect(parseTimingParam('nonsense:5,framePauseMs:abc,cameraMs:-3,idleMs:99999')).toEqual({});
    expect(parseTimingParam(null)).toEqual({});
  });

});
