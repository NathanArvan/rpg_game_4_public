import { CameraLinkService } from './camera-link.service';

describe('CameraLinkService', () => {
  it('shares cameras between registered viewports while enabled', () => {
    const link = new CameraLinkService();
    const a = link.register();
    const b = link.register();
    expect(a).not.toBe(b);
    link.publish(a, { x: 1, y: 2, zoom: 1.5 });
    expect(link.latest()).toEqual({ source: a, camera: { x: 1, y: 2, zoom: 1.5 } });
    link.enabled.set(false);
    link.publish(b, { x: 0, y: 0, zoom: 1 });
    expect(link.latest()!.source).toBe(a);
  });
});
