import { RouteType } from './catalog-api';

/** Translation key for a route's trip type. */
export function routeTypeKey(type: RouteType): string {
  return type === 'transfer' ? 'routeType.transfer' : 'routeType.dayTrip';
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
