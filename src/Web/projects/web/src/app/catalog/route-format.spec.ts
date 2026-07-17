import { routeTypeKey, seasonMonths } from './route-format';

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
