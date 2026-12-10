import {
  addDaysISO,
  addMonthsISO,
  dayOfMonthISO,
  formatDayMonth,
  formatISODateLong,
  formatMonthTitle,
  isoYear,
  minuteOfDay,
  monthLongISO,
  startOfMonthISO,
  startOfWeekISO,
} from '../../lib/datetime';
import type { RecordsByDate } from './calendarTypes';

export type CalendarViewMode = 'day' | 'week' | 'month';

export const CALENDAR_VIEW_MODES: readonly CalendarViewMode[] = ['day', 'week', 'month'];

export const VIEW_MODE_LABELS: Record<CalendarViewMode, string> = { day: 'День', week: 'Неделя', month: 'Месяц' };

export interface Period {
  mode: CalendarViewMode;
  anchor: string;
  /** Первый и последний день периода (для месяца — границы месяца, а не всей сетки). */
  start: string;
  end: string;
  /** Дни, которые нужно показать в сетке. Для месяца — шесть недель. */
  days: string[];
  label: string;
}

function weekLabel(start: string, end: string): string {
  const startYear = isoYear(start);
  const endYear = isoYear(end);
  if (startYear !== endYear) return `${formatDayMonth(start)} ${startYear} г. – ${formatDayMonth(end)} ${endYear} г.`;
  if (startOfMonthISO(start) === startOfMonthISO(end)) {
    return `${dayOfMonthISO(start)}–${dayOfMonthISO(end)} ${monthLongISO(end)} ${startYear} г.`;
  }
  return `${formatDayMonth(start)} – ${formatDayMonth(end)} ${startYear} г.`;
}

/** Утро: к этому часу прокручивается сетка без записей — ночью записи редки. */
const MORNING_MINUTES = 8 * 60;

/**
 * Позиция прокрутки суточной сетки (в минутах от полуночи) для нового периода:
 * на час выше самой ранней записи, иначе — к текущему времени, если оно показано, или к утру.
 */
export function gridScrollMinutes(byDate: RecordsByDate, showNow: boolean, nowMinutes: number): number {
  let earliest: number | null = null;
  for (const list of byDate.values()) {
    for (const { display } of list) {
      const minutes = minuteOfDay(display.parts);
      if (earliest === null || minutes < earliest) earliest = minutes;
    }
  }
  if (earliest !== null) return Math.max(0, earliest - 60);
  if (showNow) return Math.min(19 * 60, Math.max(0, nowMinutes - 4 * 60));
  return MORNING_MINUTES;
}

function periodDays(start: string, count: number): string[] {
  return Array.from({ length: count }, (_, index) => addDaysISO(start, index));
}

/** Вычисляет период для вида календаря («день», «неделя», «месяц»). */
export function computePeriod(mode: CalendarViewMode, anchor: string): Period {
  if (mode === 'day') {
    return { mode, anchor, start: anchor, end: anchor, days: [anchor], label: formatISODateLong(anchor) };
  }
  if (mode === 'week') {
    const start = startOfWeekISO(anchor);
    const end = addDaysISO(start, 6);
    return { mode, anchor, start, end, days: periodDays(start, 7), label: weekLabel(start, end) };
  }
  const start = startOfMonthISO(anchor);
  const lastDay = addDaysISO(startOfMonthISO(addMonthsISO(start, 1)), -1);
  return {
    mode,
    anchor,
    start,
    end: lastDay,
    days: periodDays(startOfWeekISO(start), 42),
    label: formatMonthTitle(start),
  };
}

/** Сдвигает опорную дату на период вперёд или назад. */
export function shiftAnchor(anchor: string, mode: CalendarViewMode, direction: 1 | -1): string {
  if (mode === 'day') return addDaysISO(anchor, direction);
  if (mode === 'week') return addDaysISO(anchor, 7 * direction);
  // В виде месяца опираемся на первое число, чтобы дата не «прыгала» по длине месяцев.
  return addMonthsISO(startOfMonthISO(anchor), direction);
}

/**
 * Диапазон UTC для запроса записей: с запасом в несколько суток с каждой стороны,
 * чтобы записи у границ периода попали в выборку при любом часовом поясе.
 */
export function periodUtcRange(start: string, end: string): { fromUtc: string; toUtc: string } {
  return {
    fromUtc: new Date(`${addDaysISO(start, -2)}T00:00:00Z`).toISOString(),
    toUtc: new Date(`${addDaysISO(end, 3)}T00:00:00Z`).toISOString(),
  };
}
