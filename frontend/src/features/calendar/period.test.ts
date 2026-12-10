import { describe, expect, it } from 'vitest';
import type { CalendarRecord } from '../../api/types';
import type { DisplayedTime } from '../../lib/datetime';
import { computePeriod, gridScrollMinutes, periodUtcRange, shiftAnchor } from './period';
import type { RecordsByDate } from './calendarTypes';

/** Минимальная запись для списка: вне теста используются только её время отображения. */
function item(date: string, hour: number, minute = 0): { record: CalendarRecord; display: DisplayedTime } {
  const record = { id: `${date}T${hour}`, title: '', text: '', images: [] } as unknown as CalendarRecord;
  const display: DisplayedTime = {
    date,
    parts: { year: 2026, month: 12, day: Number(date.slice(8)), hour, minute, second: 0 },
    zoneId: 'UTC',
    offsetMinutes: 0,
  };
  return { record, display };
}

describe('computePeriod', () => {
  it('builds a month grid of six weeks starting on Monday', () => {
    const period = computePeriod('month', '2026-11-15');
    expect(period.start).toBe('2026-11-01');
    expect(period.end).toBe('2026-11-30');
    expect(period.days).toHaveLength(42);
    expect(period.days[0]).toBe('2026-10-26'); // понедельник перед 1 ноября
    expect(period.days.at(-1)).toBe('2026-12-06');
    expect(period.label).toBe('Ноябрь 2026 г.');
  });

  it('handles February of a leap year', () => {
    const period = computePeriod('month', '2028-02-10');
    expect(period.start).toBe('2028-02-01');
    expect(period.end).toBe('2028-02-29');
  });

  it('builds a week from Monday to Sunday', () => {
    const period = computePeriod('week', '2026-11-30'); // понедельник
    expect(period.start).toBe('2026-11-30');
    expect(period.end).toBe('2026-12-06');
    expect(period.days).toHaveLength(7);
    expect(period.label).toBe('30 ноября – 6 декабря 2026 г.');
    expect(computePeriod('week', '2026-12-06').start).toBe('2026-11-30');
  });

  it('labels a week crossing the year boundary', () => {
    expect(computePeriod('week', '2027-01-01').label).toBe('28 декабря 2026 г. – 3 января 2027 г.');
  });

  it('compacts the label of a week inside one month', () => {
    expect(computePeriod('week', '2026-12-10').label).toBe('7–13 декабря 2026 г.');
  });

  it('handles a single day', () => {
    const period = computePeriod('day', '2026-11-30');
    expect(period.days).toEqual(['2026-11-30']);
    expect(period.label).toBe('пн, 30 ноября 2026 г.');
  });
});

describe('shiftAnchor', () => {
  it('moves by one day, seven days and one month', () => {
    expect(shiftAnchor('2026-11-30', 'day', 1)).toBe('2026-12-01');
    expect(shiftAnchor('2026-11-30', 'week', -1)).toBe('2026-11-23');
    expect(shiftAnchor('2026-11-30', 'month', 1)).toBe('2026-12-01');
    expect(shiftAnchor('2026-01-15', 'month', -1)).toBe('2025-12-01');
  });
});

describe('periodUtcRange', () => {
  it('pads the range to cover any time zone', () => {
    expect(periodUtcRange('2026-11-01', '2026-11-30')).toEqual({
      fromUtc: '2026-10-30T00:00:00.000Z',
      toUtc: '2026-12-03T00:00:00.000Z',
    });
  });
});

describe('gridScrollMinutes', () => {
  const byDate = (lists: [string, [number, number?][]][]): RecordsByDate =>
    new Map(lists.map(([date, times]) => [date, times.map(([hour, minute]) => item(date, hour, minute))]));

  it('scrolls an hour above the earliest record of the period', () => {
    expect(gridScrollMinutes(byDate([['2026-12-10', [[18, 30]]], ['2026-12-11', [[9]]]]), false, 0)).toBe(8 * 60);
  });

  it('never scrolls above midnight', () => {
    expect(gridScrollMinutes(byDate([['2026-12-10', [[0, 15]]]]), true, 600)).toBe(0);
  });

  it('shows the current time when the period has no records', () => {
    expect(gridScrollMinutes(byDate([]), true, 15 * 60 + 20)).toBe(11 * 60 + 20);
    // Поздним вечером линия остаётся видимой, а не прижимается к концу суток.
    expect(gridScrollMinutes(byDate([]), true, 23 * 60)).toBe(19 * 60);
  });

  it('falls back to morning when the current time is not shown', () => {
    expect(gridScrollMinutes(byDate([]), false, 15 * 60)).toBe(8 * 60);
  });
});
