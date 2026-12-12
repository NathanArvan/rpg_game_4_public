import { TestBed } from '@angular/core/testing';
import { UxVariantsService } from './ux-variants.service';

describe('UxVariantsService', () => {
  let service: UxVariantsService;

  beforeEach(() => {
    TestBed.configureTestingModule({});
    service = TestBed.inject(UxVariantsService);
  });

  it('draws every area in its default', () => {
    expect(service.variant('elevation')).toBe('chevrons');
    expect(service.isDefault()).toBeTrue();
  });

  it('picks known variants and ignores unknown ones', () => {
    service.set('elevation', 'plain');
    service.set('elevation', 'nope');
    service.set('nope', 'plain');
    expect(service.variant('elevation')).toBe('plain');
    expect(service.isDefault()).toBeFalse();
    service.reset();
    expect(service.variant('elevation')).toBe('chevrons');
  });

  it('setAll starts from the defaults', () => {
    service.set('elevation', 'plain');
    service.setAll({});
    expect(service.variant('elevation')).toBe('chevrons');
  });
});
