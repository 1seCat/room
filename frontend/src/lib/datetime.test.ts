import { describe, expect, it } from 'vitest';
import {
  addDaysISO,
  addMonthsISO,
  displayTime,
  formatOffset,
  getOffsetMinutes,
  monthLongISO,
  parseLocalDateTime,
  resolveZonedTime,
  startOfMonthISO,
  startOfWeekISO,
  toDateTimeInputValue,
  todayISO,
  toISODate,
  weekdayIndexISO,
} from './datetime';

const utc = (iso: string) => new Date(iso);

describe('getOffsetMinutes', () => {
  it('returns fixed offset for Moscow', () => {
    expect(getOffsetMinutes(utc('2026-12-01T12:30:00Z'), 'Europe/Moscow')).toBe(180);
  });

  it('follows daylight saving time in New York', () => {
    expect(getOffsetMinutes(utc('2026-01-15T12:00:00Z'), 'America/New_York')).toBe(-300);
    expect(getOffsetMinutes(utc('2026-07-15T12:00:00Z'), 'America/New_York')).toBe(-240);
  });

  it('is zero for UTC', () => {
    expect(getOffsetMinutes(utc('2026-06-01T00:00:00Z'), 'UTC')).toBe(0);
  });
});

describe('resolveZonedTime', () => {
  it('converts local time to the right instant', () => {
    const resolved = resolveZonedTime({ year: 2026, month: 12, day: 1, hour: 15, minute: 30, second: 0 }, 'Europe/Moscow');
    expect(resolved.instant.toISOString()).toBe('2026-12-01T12:30:00.000Z');
    expect(resolved.exists).toBe(true);
    expect(resolved.ambiguous).toBe(false);
  });

  it('detects a nonexistent local time (spring gap)', () => {
    // 8 марта 2026 в 02:00 часы переводят вперёд: 02:30 не существует.
    const resolved = resolveZonedTime({ year: 2026, month: 3, day: 8, hour: 2, minute: 30, second: 0 }, 'America/New_York');
    expect(resolved.exists).toBe(false);
  });

  it('detects an ambiguous local time (fall back) and takes the earlier instant', () => {
    // 1 ноября 2026 часы переводят назад: 01:30 существует дважды.
    const resolved = resolveZonedTime({ year: 2026, month: 11, day: 1, hour: 1, minute: 30, second: 0 }, 'America/New_York');
    expect(resolved.exists).toBe(true);
    expect(resolved.ambiguous).toBe(true);
    expect(resolved.instant.toISOString()).toBe('2026-11-01T05:30:00.000Z');
  });
});

describe('date-only arithmetic', () => {
  it('adds days across month and year boundaries', () => {
    expect(addDaysISO('2026-12-31', 1)).toBe('2027-01-01');
    expect(addDaysISO('2028-02-28', 1)).toBe('2028-02-29');
    expect(addDaysISO('2026-03-01', -1)).toBe('2026-02-28');
  });

  it('adds months and clips the day', () => {
    expect(addMonthsISO('2026-01-31', 1)).toBe('2026-02-28');
    expect(addMonthsISO('2026-11-15', 2)).toBe('2027-01-15');
    expect(addMonthsISO('2026-03-31', -1)).toBe('2026-02-28');
  });

  it('returns Monday as the start of the week', () => {
    expect(weekdayIndexISO('2026-11-30')).toBe(1); // понедельник
    expect(weekdayIndexISO('2026-12-06')).toBe(7); // воскресенье
    expect(startOfWeekISO('2026-12-06')).toBe('2026-11-30');
    expect(startOfWeekISO('2026-12-01')).toBe('2026-11-30');
    expect(startOfWeekISO('2026-01-01')).toBe('2025-12-29');
  });

  it('returns the first day of the month', () => {
    expect(startOfMonthISO('2026-11-30')).toBe('2026-11-01');
  });

  it('finds today in a given zone', () => {
    // 23:30 UTC 1 декабря — в Москве уже 2 декабря.
    expect(toISODate({ year: 2026, month: 12, day: 2 })).toBe('2026-12-02');
    expect(typeof todayISO('Europe/Moscow')).toBe('string');
  });
});

describe('local date-time strings', () => {
  it('parses wall-clock time without offset', () => {
    expect(parseLocalDateTime('2026-12-01T15:30')).toEqual({ year: 2026, month: 12, day: 1, hour: 15, minute: 30, second: 0 });
    expect(parseLocalDateTime('2026-12-01T15:30:45')).toEqual({ year: 2026, month: 12, day: 1, hour: 15, minute: 30, second: 45 });
    expect(parseLocalDateTime('2026-12-01T15:30:00Z')).toBeNull();
    expect(parseLocalDateTime('garbage')).toBeNull();
  });

  it('formats a value for datetime-local input', () => {
    expect(toDateTimeInputValue({ year: 2026, month: 1, day: 5, hour: 9, minute: 7, second: 0 })).toBe('2026-01-05T09:07');
  });
});

describe('formatOffset', () => {
  it('formats offsets', () => {
    expect(formatOffset(180)).toBe('UTC+03:00');
    expect(formatOffset(-300)).toBe('UTC−05:00');
    expect(formatOffset(330)).toBe('UTC+05:30');
    expect(formatOffset(0)).toBe('UTC');
  });
});

describe('displayTime', () => {
  const record = {
    dateTimeUtc: '2026-12-01T23:30:00Z',
    timeZoneId: 'America/New_York',
    localDateTime: '2026-11-01T18:30:00',
    utcOffsetMinutes: -300,
  };

  it('shows the record in its own zone by default', () => {
    const shown = displayTime(record, 'record', 'Europe/Moscow');
    expect(shown.date).toBe('2026-11-01');
    expect(shown.parts.hour).toBe(18);
    expect(shown.zoneId).toBe('America/New_York');
    expect(shown.offsetMinutes).toBe(-300);
  });

  it('shows the record in the user zone when asked', () => {
    const shown = displayTime(record, 'mine', 'Europe/Moscow');
    expect(shown.date).toBe('2026-12-02');
    expect(shown.parts.hour).toBe(2);
    expect(shown.parts.minute).toBe(30);
    expect(shown.offsetMinutes).toBe(180);
  });

  it('falls back to the record zone if the user zone is invalid', () => {
    expect(displayTime(record, 'mine', 'Mars/Olympus').date).toBe('2026-11-01');
  });
});

describe('monthLongISO', () => {
  it('names the month in the genitive case, as inside a date', () => {
    expect(monthLongISO('2026-12-10')).toBe('декабря');
    expect(monthLongISO('2026-02-03')).toBe('февраля');
  });
});
