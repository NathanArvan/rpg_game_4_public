import { TestBed } from '@angular/core/testing';
import { CenterRequest, MapCameraService } from './map-camera.service';

describe('MapCameraService', () => {
  it('passes centre requests on to the camera', () => {
    const service = TestBed.inject(MapCameraService);
    const seen: CenterRequest[] = [];
    service.centerRequests$.subscribe(r => seen.push(r));

    service.centerOn({ x: 3, y: 4 }, true);
    service.centerOn({ x: 1, y: 1 });

    expect(seen).toEqual([{ cell: { x: 3, y: 4 }, onlyIfOffscreen: true }, { cell: { x: 1, y: 1 }, onlyIfOffscreen: false }]);
  });
});
