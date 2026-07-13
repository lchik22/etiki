import { formatLocalDate, formatLocalTime } from './format';

describe('driver date formatting', () => {
  it('keeps Georgian date-only values localized without a timezone shift', () => {
    expect(formatLocalDate('2026-07-23', 'ka')).toBe('23.07.2026');
  });

  it('shows only local hours and minutes from TimeOnly values', () => {
    expect(formatLocalTime('08:30:00')).toBe('08:30');
  });
});
