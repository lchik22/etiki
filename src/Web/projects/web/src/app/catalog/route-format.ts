import { Place, RouteDetail, RouteType } from './catalog-api';

/** Translation key for a route's trip type. */
export function routeTypeKey(type: RouteType): string {
  return type === 'transfer' ? 'routeType.transfer' : 'routeType.dayTrip';
}

/** A geocoded point on a route, ordered from departure (0) through the stops. */
export interface MapPoint {
  lat: number;
  lng: number;
  label: string;
  /** 0 for the departure point, then 1..n following stop order. */
  order: number;
}

/**
 * Ordered list of plottable points for a route's map: the departure place
 * followed by each stop that carries coordinates. Places missing a latitude or
 * longitude are skipped, so a route with no geocoded places yields an empty list
 * and no map is drawn.
 */
export function mapPoints(route: RouteDetail): MapPoint[] {
  const points: MapPoint[] = [];
  const departure = toPoint(route.departurePlace, 0);
  if (departure) {
    points.push(departure);
  }
  route.stops.forEach((stop, index) => {
    const point = toPoint(stop.place, index + 1);
    if (point) {
      points.push(point);
    }
  });
  return points;
}

function toPoint(place: Place, order: number): MapPoint | null {
  if (place.lat === null || place.lng === null) {
    return null;
  }
  return { lat: place.lat, lng: place.lng, label: place.nameEn, order };
}

/**
 * Human-readable availability window (e.g. "May – October"), or null when the
 * route runs year-round (no month bounds). Month names come from locale data,
 * not translated copy.
 */
export function seasonMonths(from: number | null, to: number | null): string | null {
  if (!from || !to) {
    return null;
  }
  return `${monthName(from)} – ${monthName(to)}`;
}

function monthName(month: number): string {
  return new Date(Date.UTC(2000, month - 1, 1)).toLocaleString('en-US', {
    month: 'long',
    timeZone: 'UTC',
  });
}
