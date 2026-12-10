/**
 * Работа с датами и часовыми поясами без сторонних библиотек.
 *
 * Календарная дата — строка «ГГГГ-ММ-ДД» (DateOnly): это просто дата в каком-то поясе, без момента времени.
 * Момент времени — объект Date (внутри всегда UTC).
 */

export interface DateParts {
  year: number;
  month: number;
  day: number;
  hour: number;
  minute: number;
  second: number;
}

export type DateOnly = string;

const UTC = 'UTC';
const RU = 'ru-RU';
const MINUTE_MS = 60_000;
const DAY_MS = 24 * 60 * MINUTE_MS;

const formatters = new Map<string, Intl.DateTimeFormat>();

function formatter(cacheKey: string, create: () => Intl.DateTimeFormat): Intl.DateTimeFormat {
  let result = formatters.get(cacheKey);
  if (!result) {
    result = create();
    formatters.set(cacheKey, result);
  }
  return result;
}

function zoneFormatter(timeZone: string): Intl.DateTimeFormat {
  return formatter(`parts|${timeZone}`, () =>
    new Intl.DateTimeFormat('en-US', {
      timeZone,
      hourCycle: 'h23',
      year: 'numeric',
      month: 'numeric',
      day: 'numeric',
      hour: 'numeric',
      minute: 'numeric',
      second: 'numeric',
    }),
  );
}

export function isValidTimeZone(timeZone: string): boolean {
  if (!timeZone) return false;
  try {
    zoneFormatter(timeZone);
    return true;
  } catch {
    return false;
  }
}

/** Части локального времени (часы, минуты, дата) для момента времени в заданном поясе. */
export function getZonedParts(instant: Date, timeZone: string): DateParts {
  const parts: DateParts = { year: 0, month: 0, day: 0, hour: 0, minute: 0, second: 0 };
  for (const part of zoneFormatter(timeZone).formatToParts(instant)) {
    const value = Number(part.value);
    switch (part.type) {
      case 'year': parts.year = value; break;
      case 'month': parts.month = value; break;
      case 'day': parts.day = value; break;
      case 'hour': parts.hour = value; break;
      case 'minute': parts.minute = value; break;
      case 'second': parts.second = value; break;
      default: break;
    }
  }
  return parts;
}

/** Смещение пояса относительно UTC в минутах для заданного момента. Для Москвы — 180. */
export function getOffsetMinutes(instant: Date, timeZone: string): number {
  const truncated = new Date(Math.floor(instant.getTime() / MINUTE_MS) * MINUTE_MS);
  const parts = getZonedParts(truncated, timeZone);
  const asUtc = Date.UTC(parts.year, parts.month - 1, parts.day, parts.hour, parts.minute);
  return Math.round((asUtc - truncated.getTime()) / MINUTE_MS);
}

export interface ResolvedZonedTime {
  instant: Date;
  /** Ложь, если такого локального времени не существует (весенний перевод часов). */
  exists: boolean;
  /** Истина, если локальное время существует дважды (осенний перевод часов). */
  ambiguous: boolean;
}

function sameWallClock(a: DateParts, b: DateParts): boolean {
  return a.year === b.year && a.month === b.month && a.day === b.day
    && a.hour === b.hour && a.minute === b.minute && a.second === b.second;
}

/**
 * Переводит локальное время в поясе в момент UTC. Для двусмысленного времени берёт более ранний момент.
 */
export function resolveZonedTime(parts: DateParts, timeZone: string): ResolvedZonedTime {
  const wall = Date.UTC(parts.year, parts.month - 1, parts.day, parts.hour, parts.minute, parts.second);
  // Смещение пояса могло измениться рядом с этим временем (перевод часов), поэтому берём смещения
  // как до, так и после — сутки в каждую сторону достаточно для любого реального перехода.
  const offsets = new Set([
    getOffsetMinutes(new Date(wall - DAY_MS), timeZone),
    getOffsetMinutes(new Date(wall), timeZone),
    getOffsetMinutes(new Date(wall + DAY_MS), timeZone),
  ]);
  const valid = [...offsets]
    .map((offset) => new Date(wall - offset * MINUTE_MS))
    .filter((candidate) => sameWallClock(getZonedParts(candidate, timeZone), parts))
    .sort((a, b) => a.getTime() - b.getTime());
  const [earliest] = valid;
  // Для несуществующего времени возвращаем ближайший момент — он пригодится для оценки смещения.
  if (!earliest) {
    const fallback = new Date(wall - getOffsetMinutes(new Date(wall), timeZone) * MINUTE_MS);
    return { instant: fallback, exists: false, ambiguous: false };
  }
  return { instant: earliest, exists: true, ambiguous: valid.length > 1 };
}

const pad2 = (value: number): string => String(value).padStart(2, '0');

export function toISODate(parts: { year: number; month: number; day: number }): DateOnly {
  return `${parts.year}-${pad2(parts.month)}-${pad2(parts.day)}`;
}

export function parseISODate(iso: string): { year: number; month: number; day: number } | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  if (!match) return null;
  return { year: Number(match[1]), month: Number(match[2]), day: Number(match[3]) };
}

/** Полнонь UTC — опорная точка для арифметики над календарными датами (не зависит от поясов). */
export function isoToUTCDate(iso: string): Date {
  const parts = parseISODate(iso);
  return new Date(Date.UTC(parts?.year ?? 1970, (parts?.month ?? 1) - 1, parts?.day ?? 1));
}

export function addDaysISO(iso: string, days: number): DateOnly {
  const date = isoToUTCDate(iso);
  date.setUTCDate(date.getUTCDate() + days);
  return toISODate({ year: date.getUTCFullYear(), month: date.getUTCMonth() + 1, day: date.getUTCDate() });
}

function daysInMonth(year: number, month: number): number {
  return new Date(Date.UTC(year, month, 0)).getUTCDate();
}

/** Сдвигает дату на несколько месяцев; лишний день месяца обрезается (31 января → 28 февраля). */
export function addMonthsISO(iso: string, months: number): DateOnly {
  const parts = parseISODate(iso);
  if (!parts) return iso;
  const total = parts.year * 12 + (parts.month - 1) + months;
  const year = Math.floor(total / 12);
  const month = total - year * 12 + 1;
  return toISODate({ year, month, day: Math.min(parts.day, daysInMonth(year, month)) });
}

/** Сегодняшняя дата в заданном поясе. */
export function todayISO(timeZone: string): DateOnly {
  return toISODate(getZonedParts(new Date(), timeZone));
}

/** Номер дня недели: 1 — понедельник, 7 — воскресенье. */
export function weekdayIndexISO(iso: string): number {
  return ((isoToUTCDate(iso).getUTCDay() + 6) % 7) + 1;
}

export const WEEKDAYS_SHORT = ['пн', 'вт', 'ср', 'чт', 'пт', 'сб', 'вс'] as const;

/** «пн» … «вс» */
export function weekdayShortISO(iso: string): string {
  return WEEKDAYS_SHORT[weekdayIndexISO(iso) - 1] ?? '';
}

export function dayOfMonthISO(iso: string): number {
  return Number(iso.slice(8, 10));
}

/** «ноя» — короткое название месяца даты. */
export function monthShortISO(iso: string): string {
  return labelFormatter({ month: 'short' }).format(isoToUTCDate(iso)).replace('.', '');
}

/** Понедельник недели, в которую попадает дата. */
export function startOfWeekISO(iso: string): DateOnly {
  return addDaysISO(iso, 1 - weekdayIndexISO(iso));
}

export function startOfMonthISO(iso: string): DateOnly {
  const parts = parseISODate(iso);
  return parts ? toISODate({ year: parts.year, month: parts.month, day: 1 }) : iso;
}

const LOCAL_DATETIME = /^(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2})(?::(\d{2}))?$/;

/** Разбирает локальное время без смещения: «2026-12-01T15:30» или «2026-12-01T15:30:00». */
export function parseLocalDateTime(value: string): DateParts | null {
  const match = LOCAL_DATETIME.exec(value.trim());
  if (!match) return null;
  return {
    year: Number(match[1]),
    month: Number(match[2]),
    day: Number(match[3]),
    hour: Number(match[4]),
    minute: Number(match[5]),
    second: Number(match[6] ?? 0),
  };
}

/** Значение для поля <input type="datetime-local">. */
export function toDateTimeInputValue(parts: DateParts): string {
  return `${toISODate(parts)}T${pad2(parts.hour)}:${pad2(parts.minute)}`;
}

/** Дата и время в поясе в виде, понятном полю ввода (с точностью до минуты). */
export function toLocalInputValue(instant: Date, timeZone: string): string {
  return toDateTimeInputValue({ ...getZonedParts(instant, timeZone), second: 0 });
}

function labelFormatter(options: Intl.DateTimeFormatOptions): Intl.DateTimeFormat {
  const key = `label|${JSON.stringify(options)}`;
  return formatter(key, () => new Intl.DateTimeFormat(RU, { ...options, timeZone: UTC }));
}

/** «Ноябрь 2026 г.» */
export function formatMonthTitle(iso: string): string {
  const text = labelFormatter({ month: 'long', year: 'numeric' }).format(isoToUTCDate(iso));
  return text.charAt(0).toUpperCase() + text.slice(1);
}

/**
 * «декабря» — месяц в родительном падеже, как в дате «13 декабря».
 * Одиночный `month: 'long'` даёт именительный падёж («декабрь»), поэтому месяц берётся из полной даты.
 */
export function monthLongISO(iso: string): string {
  const month = labelFormatter({ day: 'numeric', month: 'long' })
    .formatToParts(isoToUTCDate(iso))
    .find((part) => part.type === 'month');
  return month?.value ?? '';
}

/** «ср, 2 декабря 2026 г.» */
export function formatISODateLong(iso: string): string {
  return labelFormatter({ weekday: 'short', day: 'numeric', month: 'long', year: 'numeric' }).format(isoToUTCDate(iso));
}

/** «ср, 2 дек.» — для заголовков сетки. */
export function formatISODateShort(iso: string): string {
  return labelFormatter({ weekday: 'short', day: 'numeric', month: 'short' }).format(isoToUTCDate(iso));
}

/** «2 декабря» */
export function formatDayMonth(iso: string): string {
  return labelFormatter({ day: 'numeric', month: 'long' }).format(isoToUTCDate(iso));
}

/** Год даты. */
export function isoYear(iso: string): number {
  return parseISODate(iso)?.year ?? 1970;
}

export function formatTimeHM(parts: { hour: number; minute: number }): string {
  return `${pad2(parts.hour)}:${pad2(parts.minute)}`;
}

/** «UTC+03:00», «UTC−05:00», «UTC». */
export function formatOffset(minutes: number): string {
  if (minutes === 0) return 'UTC';
  const sign = minutes > 0 ? '+' : '−';
  const absolute = Math.abs(minutes);
  return `UTC${sign}${pad2(Math.floor(absolute / 60))}:${pad2(absolute % 60)}`;
}

function instantFormatter(timeZone: string): Intl.DateTimeFormat {
  return formatter(`instant|${timeZone}`, () =>
    new Intl.DateTimeFormat(RU, {
      timeZone,
      hourCycle: 'h23',
      day: 'numeric',
      month: 'short',
      year: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
    }));
}

/** «2 дек. 2026 г., 02:30» — момент времени в заданном поясе. */
export function formatInstant(instant: Date, timeZone: string): string {
  try {
    return instantFormatter(timeZone).format(instant);
  } catch {
    return instantFormatter(UTC).format(instant);
  }
}

export function formatUtc(instant: Date): string {
  const parts = getZonedParts(instant, UTC);
  return `${toISODate(parts)} ${formatTimeHM(parts)}`;
}

// --- Правило отображения времени в календаре ---

/**
 * `record` — запись показывается в поясе, сохранённом для неё (по умолчанию);
 * `mine` — в поясе текущего пользователя.
 */
export type DisplayRule = 'record' | 'mine';

export interface DisplayedTime {
  /** Календарная дата записи по выбранному правилу. */
  date: DateOnly;
  parts: DateParts;
  zoneId: string;
  offsetMinutes: number;
}

export function minuteOfDay(parts: { hour: number; minute: number }): number {
  return parts.hour * 60 + parts.minute;
}

/** Определяет, на какую дату и в какое время попадает запись при выбранном правиле отображения. */
export function displayTime(
  record: { dateTimeUtc: string; timeZoneId: string; localDateTime: string; utcOffsetMinutes: number },
  rule: DisplayRule,
  myZone: string,
): DisplayedTime {
  const instant = new Date(record.dateTimeUtc);
  if (rule === 'mine' && isValidTimeZone(myZone)) {
    const parts = getZonedParts(instant, myZone);
    return { date: toISODate(parts), parts, zoneId: myZone, offsetMinutes: getOffsetMinutes(instant, myZone) };
  }
  const local = parseLocalDateTime(record.localDateTime);
  if (local) {
    return { date: toISODate(local), parts: local, zoneId: record.timeZoneId, offsetMinutes: record.utcOffsetMinutes };
  }
  const utc = getZonedParts(instant, UTC);
  return { date: toISODate(utc), parts: utc, zoneId: UTC, offsetMinutes: 0 };
}

// --- Список часовых поясов ---

const FALLBACK_ZONES = [
  'UTC', 'Europe/Moscow', 'Europe/Kaliningrad', 'Europe/Samara', 'Asia/Yekaterinburg', 'Asia/Omsk',
  'Asia/Krasnoyarsk', 'Asia/Irkutsk', 'Asia/Yakutsk', 'Asia/Vladivostok', 'Asia/Kamchatka', 'Asia/Tbilisi',
  'Asia/Almaty', 'Asia/Tashkent', 'Asia/Baku', 'Asia/Yerevan', 'Asia/Minsk', 'Asia/Jerusalem', 'Asia/Dubai',
  'Asia/Kolkata', 'Asia/Shanghai', 'Asia/Tokyo', 'Asia/Seoul', 'Asia/Singapore', 'Asia/Bangkok',
  'Europe/Istanbul', 'Europe/Astana', 'Europe/London', 'Europe/Paris', 'Europe/Berlin', 'Europe/Madrid',
  'Europe/Rome', 'Europe/Warsaw', 'Europe/Kyiv', 'Europe/Amsterdam', 'Europe/Stockholm', 'Europe/Helsinki',
  'Europe/Athens', 'Europe/Lisbon', 'America/New_York', 'America/Chicago', 'America/Denver', 'America/Los_Angeles',
  'America/Anchorage', 'America/Sao_Paulo', 'America/Argentina/Buenos_Aires', 'America/Toronto', 'America/Mexico_City',
  'Africa/Cairo', 'Africa/Johannesburg', 'Australia/Sydney', 'Australia/Perth', 'Pacific/Auckland',
];

let zoneCache: string[] | null = null;

/** Все доступные браузеру пояса IANA. */
export function listTimeZones(): string[] {
  if (zoneCache) return zoneCache;
  const supported = (Intl as unknown as { supportedValuesOf?: (key: string) => string[] }).supportedValuesOf;
  let zones: string[] = [];
  try {
    zones = supported?.('timeZone') ?? [];
  } catch {
    zones = [];
  }
  if (zones.length < 50) zones = FALLBACK_ZONES;
  zoneCache = [...new Set(zones)].sort();
  return zoneCache;
}

const REGION_LABELS: Record<string, string> = {
  Europe: 'Европа', Asia: 'Азия', America: 'Америка', Australia: 'Австралия', Africa: 'Африка',
  Pacific: 'Тихий океан', Indian: 'Индийский океан', Atlantic: 'Атлантика', Arctic: 'Арктика',
  Antarctica: 'Антарктида', Etc: 'Прочее', US: 'США', Canada: 'Канада', Mexico: 'Мексика',
  Brazil: 'Бразилия', Chile: 'Чили', Argentina: 'Аргентина',
};

export interface TimeZoneGroup {
  region: string;
  label: string;
  zones: string[];
}

/** Группирует пояса по региону для выпадающего списка. */
export function groupTimeZones(zones: string[]): TimeZoneGroup[] {
  const groups = new Map<string, string[]>();
  for (const zone of zones) {
    const slash = zone.indexOf('/');
    const region = slash > 0 ? zone.slice(0, slash) : 'Etc';
    const list = groups.get(region);
    if (list) list.push(zone);
    else groups.set(region, [zone]);
  }
  const utcGroup = groups.get('Etc');
  if (utcGroup?.includes('UTC')) {
    groups.set('Etc', ['UTC', ...utcGroup.filter((zone) => zone !== 'UTC')]);
  }
  return [...groups.entries()]
    .map(([region, list]) => ({ region, label: REGION_LABELS[region] ?? region, zones: list }))
    .sort((a, b) => a.label.localeCompare(b.label, 'ru'));
}

/** Имя города без региона: «Europe/Moscow» → «Moscow». */
export function zoneCity(zone: string): string {
  const slash = zone.indexOf('/');
  if (slash < 0) return zone;
  return zone.slice(slash + 1).replaceAll('_', ' ');
}

/** Пояс устройства, если браузер его сообщает. */
export function detectDeviceTimeZone(): string {
  try {
    const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
    return isValidTimeZone(zone) ? zone : 'UTC';
  } catch {
    return 'UTC';
  }
}
