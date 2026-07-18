import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  OnDestroy,
  afterNextRender,
  input,
  viewChild,
} from '@angular/core';

// Type-only import: erased at compile time, so the browser-global-touching
// Leaflet module is never loaded during server rendering. The runtime module is
// pulled in with a dynamic import below, in the browser only.
import type * as Leaflet from 'leaflet';

import { MapPoint } from '../../catalog/route-format';

/**
 * Renders an ordered route (departure + stops) on an OpenStreetMap map. The map
 * is initialised only in the browser; the server emits an empty container. The
 * itinerary's textual stop list carries the indexable content.
 */
@Component({
  selector: 'app-route-map',
  imports: [],
  templateUrl: './route-map.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RouteMap implements OnDestroy {
  readonly points = input.required<MapPoint[]>();
  readonly label = input<string>('');

  private readonly host = viewChild.required<ElementRef<HTMLDivElement>>('host');
  private map: Leaflet.Map | null = null;

  constructor() {
    afterNextRender(() => void this.render());
  }

  ngOnDestroy(): void {
    this.map?.remove();
    this.map = null;
  }

  private async render(): Promise<void> {
    const points = this.points();
    if (points.length === 0) {
      return;
    }

    // Leaflet ships as a UMD/CommonJS module: the production bundler places its
    // API under `default`, while the dev server exposes it at the top level.
    // Normalise to whichever carries the API so `L.map(...)` resolves in both —
    // top-level access works in dev but is undefined in the production bundle.
    const leaflet = await import('leaflet');
    const L = ((leaflet as { default?: unknown }).default ??
      leaflet) as typeof import('leaflet');
    const map = L.map(this.host().nativeElement, { scrollWheelZoom: false });
    this.map = map;

    L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 18,
      attribution: '© OpenStreetMap contributors',
    }).addTo(map);

    const latLngs = points.map((p) => [p.lat, p.lng] as [number, number]);
    if (latLngs.length > 1) {
      L.polyline(latLngs, { color: '#111827', weight: 3, opacity: 0.7 }).addTo(map);
    }

    for (const point of points) {
      L.marker([point.lat, point.lng], {
        title: point.label,
        icon: L.divIcon({
          className: 'route-marker',
          html: `<span>${point.order === 0 ? '★' : point.order}</span>`,
          iconSize: [26, 26],
          iconAnchor: [13, 13],
        }),
      }).addTo(map);
    }

    if (latLngs.length === 1) {
      map.setView(latLngs[0], 11);
    } else {
      map.fitBounds(latLngs, { padding: [32, 32] });
    }
  }
}
