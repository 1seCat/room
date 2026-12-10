/** Утилиты отображения, не связанные с датами. */

export function cls(...parts: Array<string | false | null | undefined>): string {
  return parts.filter(Boolean).join(' ');
}

/** «1,2 МБ», «512 КБ», «2 ГБ». */
export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes < 0) return '—';
  const units = ['Б', 'КБ', 'МБ', 'ГБ'];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit += 1;
  }
  const rounded = unit > 0 && value < 10 ? value.toFixed(1).replace('.', ',') : String(Math.round(value));
  return `${rounded} ${units[unit]}`;
}

/** Обрезает текст до заданной длины, добавляя многоточие. */
export function truncate(text: string, maxLength: number): string {
  const line = text.trim().split(/\s+/).join(' ');
  return line.length > maxLength ? `${line.slice(0, maxLength - 1).trimEnd()}…` : line;
}

/** Безопасное чтение из localStorage: в хранилище могут быть устаревшие или повреждённые значения. */
export function readStoredString(key: string, allowed: readonly string[]): string | null {
  try {
    const value = window.localStorage.getItem(key);
    return value && allowed.includes(value) ? value : null;
  } catch {
    return null;
  }
}

export function storeString(key: string, value: string): void {
  try {
    window.localStorage.setItem(key, value);
  } catch {
    // Хранилище недоступно (приватный режим, квота) — работаем без запоминания.
  }
}

/** «30.11.26, 12:40» — момент времени в поясе устройства, для служебных подписей. */
export function formatDateTime(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  return new Intl.DateTimeFormat('ru-RU', { dateStyle: 'short', timeStyle: 'short' }).format(date);
}
