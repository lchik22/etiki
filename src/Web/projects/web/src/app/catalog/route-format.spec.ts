import { Place, RouteDetail } from './catalog-api';
import { mapPoints, routeTypeKey, seasonMonths } from './route-format';

function place(name: string, lat: number | null, lng: number | null): Place {
  return {
    slug: name.toLowerCase().replace(/\s+/g, '-'),
    nameEn: name,
    region: 'Test',
    lat,
    lng,
    tags: [],
    openMonthFrom: null,
    openMonthTo: null,
    hoursNote: null,
    fourWdRequired: false,
    descriptionEn: null,
    photos: [],
  };
}

function route(departure: Place, stopPlaces: Place[]): RouteDetail {
  return {
    slug: 'r',
    titleEn: 'R',
    summaryEn: '',
    type: 'day_trip',
    durationHours: 1,
    activeMonthFrom: null,
    activeMonthTo: null,
    departurePlace: departure,
    stops: stopPlaces.map((p, i) => ({ order: i + 1, stayMinutes: 0, noteEn: null, place: p })),
    prices: [],
    reviewSummary: { reviewCount: 0, averageRating: null },
    reviews: [],
  };
}

describe('routeTypeKey', () => {
  it('maps trip types to translation keys', () => {
    expect(routeTypeKey('transfer')).toBe('routeType.transfer');
    expect(routeTypeKey('day_trip')).toBe('routeType.dayTrip');
  });
});

describe('seasonMonths', () => {
  it('formats a full month range', () => {
    expect(seasonMonths(5, 10)).toBe('May – October');
  });

  it('returns null when the route has no month bounds', () => {
    expect(seasonMonths(null, null)).toBeNull();
  });

  it('returns null when only one bound is set', () => {
    expect(seasonMonths(5, null)).toBeNull();
    expect(seasonMonths(null, 10)).toBeNull();
  });
});

describe('mapPoints', () => {
  it('orders departure first, then stops, numbering from zero', () => {
    const result = mapPoints(
      route(place('Tbilisi', 41.7, 44.8), [
        place('Gudauri', 42.4, 44.4),
        place('Kazbegi', 42.6, 44.6),
      ]),
    );
    expect(result).toEqual([
      { lat: 41.7, lng: 44.8, label: 'Tbilisi', order: 0 },
      { lat: 42.4, lng: 44.4, label: 'Gudauri', order: 1 },
      { lat: 42.6, lng: 44.6, label: 'Kazbegi', order: 2 },
    ]);
  });

  it('skips places without coordinates but keeps stop numbering by position', () => {
    const result = mapPoints(
      route(place('Tbilisi', 41.7, 44.8), [
        place('Unknown', null, null),
        place('Kazbegi', 42.6, 44.6),
      ]),
    );
    expect(result).toEqual([
      { lat: 41.7, lng: 44.8, label: 'Tbilisi', order: 0 },
      { lat: 42.6, lng: 44.6, label: 'Kazbegi', order: 2 },
    ]);
  });

  it('returns an empty list when no place has coordinates', () => {
    expect(mapPoints(route(place('Tbilisi', null, null), [place('Kazbegi', null, null)]))).toEqual(
      [],
    );
  });
});
