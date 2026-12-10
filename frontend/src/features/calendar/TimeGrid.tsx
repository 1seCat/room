import { useEffect, useRef, useState, type CSSProperties, type MouseEvent, type RefObject } from 'react';
import { dayOfMonthISO, formatTimeHM, getZonedParts, minuteOfDay, monthShortISO, weekdayShortISO, type DateOnly } from '../../lib/datetime';
import { cls } from '../../lib/format';
import { gridScrollMinutes } from './period';
import type { CalendarGridProps } from './calendarTypes';

const HOUR_HEIGHT = 56;
const MINUTES_PER_DAY = 24 * 60;
const SLOT_MINUTES = 30;

/**
 * Текущее время суток в поясе сетки, обновляется раз в минуту.
 * Возвращает минуты для отрисовки и реф с тем же значением — его читают без подписки на обновления.
 */
function useNowMinutes(timeZone: string | null): [number, RefObject<number>] {
  const [minutes, setMinutes] = useState(0);
  const ref = useRef(0);
  useEffect(() => {
    if (!timeZone) return;
    const update = () => {
      const now = getZonedParts(new Date(), timeZone);
      ref.current = now.hour * 60 + now.minute;
      setMinutes(ref.current);
    };
    update();
    const timer = window.setInterval(update, 60_000);
    return () => window.clearInterval(timer);
  }, [timeZone]);
  return [minutes, ref];
}

const pad2 = (value: number) => String(value).padStart(2, '0');

interface TimeGridProps extends CalendarGridProps {
  /**
   * Ключ диапазона, записи которого показаны. Изменяется, когда для нового периода получен ответ,
   * и остаётся прежним при изменении отдельной записи, поиске и фоновой перезагрузке.
   */
  dataKey: string | null;
  /**
   * Пояс, в котором показано время сетки, или `null`, если единого пояса нет
   * (при правиле «время в поясе записи» у каждой записи свой пояс). Влияет на линию текущего времени.
   */
  nowZone: string | null;
}

/** Сетка дня или недели по часам. Запись занимает свой часовой интервал. */
export function TimeGrid({ days, byDate, today, writable, dataKey, nowZone, onSlot, onSelect }: TimeGridProps) {
  const scrollRef = useRef<HTMLDivElement>(null);
  const [nowMinutes, nowRef] = useNowMinutes(nowZone);
  const showNow = nowZone !== null && days.includes(today);

  // Прокрутка — один раз на период, когда его записи уже получены. Список меняется и при изменении
  // записи, и при поиске, и при перезагрузке после возврата на вкладку: тогда дёргать сетку нельзя,
  // пользователь мог прокрутить её сам. Поэтому следим за ключом данных, а не за самим списком:
  // byDate обновляется в том же коммите, что и dataKey или nowZone.
  useEffect(() => {
    if (!dataKey) return;
    const target = gridScrollMinutes(byDate, showNow, nowRef.current);
    scrollRef.current?.scrollTo({ top: target * (HOUR_HEIGHT / 60) });
  }, [dataKey, nowZone, showNow, nowRef]);

  const layout = { '--days': days.length, '--hour-height': `${HOUR_HEIGHT}px` } as CSSProperties;

  const onColumnClick = (date: DateOnly) => (event: MouseEvent<HTMLDivElement>) => {
    const rect = event.currentTarget.getBoundingClientRect();
    const raw = ((event.clientY - rect.top) / rect.height) * MINUTES_PER_DAY;
    const minutes = Math.min(MINUTES_PER_DAY - SLOT_MINUTES, Math.max(0, Math.floor(raw / SLOT_MINUTES) * SLOT_MINUTES));
    onSlot(date, minutes);
  };

  return (
    <div className="time-grid" style={layout} ref={scrollRef}>
      <div className="time-grid__header" style={layout}>
        <div className="time-grid__gutter" />
        {days.map((date) => (
          <div key={date} className={cls('time-grid__dayhead', date === today && 'time-grid__dayhead--today')}>
            <span className="time-grid__weekday">{weekdayShortISO(date)}</span>
            <span className="time-grid__date">{dayOfMonthISO(date)} {monthShortISO(date)}</span>
          </div>
        ))}
      </div>

      <div className="time-grid__body" style={layout}>
        <div className="time-grid__hours" aria-hidden="true">
          {Array.from({ length: 24 }, (_, hour) => (
            <div key={hour} className="time-grid__hour">{pad2(hour)}:00</div>
          ))}
        </div>
        {days.map((date) => {
          const items = byDate.get(date) ?? [];
          return (
            <div
              key={date}
              className={cls('time-grid__column', writable && 'time-grid__column--writable', date === today && 'time-grid__column--today')}
              onClick={writable ? onColumnClick(date) : undefined}
            >
              {items.map(({ record, display }) => (
                <button
                  type="button"
                  key={record.id}
                  className="time-event"
                  style={{ top: `${(minuteOfDay(display.parts) / MINUTES_PER_DAY) * 100}%` }}
                  title={`${formatTimeHM(display.parts)} — ${record.title}`}
                  onClick={(event) => {
                    event.stopPropagation();
                    onSelect(record);
                  }}
                >
                  <span className="time-event__time">{formatTimeHM(display.parts)}</span>
                  <span className="time-event__title">{record.title || 'Без заголовка'}</span>
                </button>
              ))}
              {/* Линия текущего времени имеет смысл только там, где у всей сетки один пояс. */}
              {showNow && date === today && (
                <div className="time-grid__now" style={{ top: `${(nowMinutes / MINUTES_PER_DAY) * 100}%` }} aria-hidden="true" />
              )}
            </div>
          );
        })}
      </div>
    </div>
  );
}
